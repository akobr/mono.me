using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Features;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Security;

public class MachineAuthenticationMiddleware : IFunctionsWorkerMiddleware
{
    private const string ApiKeyPrefix = "ApiKey ";

    private readonly ILogger<MachineAuthenticationMiddleware> _logger;

    public MachineAuthenticationMiddleware(ILogger<MachineAuthenticationMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var httpReqData = await context.GetHttpRequestDataAsync();

        if (httpReqData is null)
        {
            await next(context);
            return;
        }

        var availability = context.InstanceServices.GetRequiredService<IDeploymentAvailability>();

        // Extract optional certificate header.
        var certificate = TryExtractCertificate(httpReqData, availability.Current.MachineAuthentication, out var certError);

        if (certError)
        {
            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        // Extract optional API key.
        string? rawApiKey = null;

        if (httpReqData.Headers.TryGetValues("Authorization", out var authValues))
        {
            var apiKeyValue = authValues.FirstOrDefault(v => v.StartsWith(ApiKeyPrefix, StringComparison.OrdinalIgnoreCase));

            if (apiKeyValue is not null)
            {
                rawApiKey = apiKeyValue[ApiKeyPrefix.Length..];

                if (string.IsNullOrWhiteSpace(rawApiKey))
                {
                    await RespondUnauthorizedAsync(context, httpReqData);
                    return;
                }
            }
        }

        // Pass-through: no machine credentials present.
        if (certificate is null && rawApiKey is null)
        {
            await next(context);
            return;
        }

        // Validate credentials.
        Accessing.Model.ClientCertificateValidationResult? certResult = null;
        ApiKeyValidationResult? apiKeyResult = null;

        if (certificate is not null)
        {
            var validator = context.InstanceServices.GetRequiredService<IClientCertificateValidator>();
            certResult = await validator.ValidateAsync(certificate);

            if (certResult is null)
            {
                _logger.LogWarning("Invalid client certificate presented for {Url}", httpReqData.Url.AbsolutePath);
                await RespondUnauthorizedAsync(context, httpReqData);
                return;
            }
        }

        if (rawApiKey is not null)
        {
            var apiKeyValidator = context.InstanceServices.GetRequiredService<IApiKeyValidator>();
            apiKeyResult = await apiKeyValidator.ValidateAsync(rawApiKey);

            if (apiKeyResult is null)
            {
                _logger.LogWarning("Invalid API key presented for {Url}", httpReqData.Url.AbsolutePath);
                await RespondUnauthorizedAsync(context, httpReqData);
                return;
            }
        }

        // Reconcile identity.
        string organization;
        string project;
        string machineAccessId;
        IReadOnlyList<MachineScope> scopes;

        if (certResult is not null && apiKeyResult is not null)
        {
            // Both present: they must be of one project, exactly: names that differ by case are two projects.
            if (certResult.Kind == Accessing.Model.ClientCertificateKind.Machine)
            {
                if (!string.Equals(certResult.Organization, apiKeyResult.Organization, StringComparison.Ordinal)
                    || !string.Equals(certResult.Project, apiKeyResult.Project, StringComparison.Ordinal)
                    || !string.Equals(certResult.MachineAccessId, apiKeyResult.MachineAccessId, StringComparison.Ordinal))
                {
                    _logger.LogWarning("Certificate and API key identity mismatch");
                    await RespondUnauthorizedAsync(context, httpReqData);
                    return;
                }

                organization = certResult.Organization;
                project = certResult.Project;
                machineAccessId = certResult.MachineAccessId!;
                scopes = certResult.Scopes;
            }
            else
            {
                // Shared certificate: identity comes from the API key.
                if (!string.Equals(certResult.Organization, apiKeyResult.Organization, StringComparison.Ordinal)
                    || !string.Equals(certResult.Project, apiKeyResult.Project, StringComparison.Ordinal))
                {
                    _logger.LogWarning("Shared certificate and API key organization/project mismatch");
                    await RespondUnauthorizedAsync(context, httpReqData);
                    return;
                }

                organization = apiKeyResult.Organization;
                project = apiKeyResult.Project;
                machineAccessId = apiKeyResult.MachineAccessId;
                scopes = apiKeyResult.Scopes;
            }
        }
        else if (certResult is not null)
        {
            if (certResult.Kind == Accessing.Model.ClientCertificateKind.Shared)
            {
                // Shared certificate without API key is rejected.
                _logger.LogWarning("Shared certificate presented without API key for {Url}", httpReqData.Url.AbsolutePath);
                await RespondUnauthorizedAsync(context, httpReqData);
                return;
            }

            organization = certResult.Organization;
            project = certResult.Project;
            machineAccessId = certResult.MachineAccessId!;
            scopes = certResult.Scopes;
        }
        else
        {
            // API key only.
            organization = apiKeyResult!.Organization;
            project = apiKeyResult.Project;
            machineAccessId = apiKeyResult.MachineAccessId;
            scopes = apiKeyResult.Scopes;
        }

        // The machine presents what its own kind requires, and the project still enables that kind.
        var hasCert = certResult is not null;
        var hasApiKey = apiKeyResult is not null;
        var machineKind = ResolveMachineKind(certResult, apiKeyResult);

        // A certificate whose machine kind is unknown can't show what its machine has to present.
        if (machineKind is not { } kind)
        {
            _logger.LogWarning("Certificate of a machine without a credential kind for {Url}", httpReqData.Url.AbsolutePath);
            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        // A shared certificate is the certificate half of a CertificateAndApiKey login. Any other machine that
        // presents one is refused, so the certificate can't satisfy the policy or the mTLS secret delivery for it.
        if (certResult?.Kind == Accessing.Model.ClientCertificateKind.Shared
            && kind != MachineCredentialKind.CertificateAndApiKey)
        {
            _logger.LogWarning(
                "Shared certificate presented by a {MachineKind} machine for {Url}",
                kind, httpReqData.Url.AbsolutePath);
            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        var policyStore = context.InstanceServices.GetRequiredService<IMachineAuthenticationPolicyStore>();
        var offered = await availability.GetForAsync(kind, context.CancellationToken);
        var policy = await policyStore.GetEffectiveAsync(organization, project, offered.MachineAuthentication);

        if (!policy.IsEnabled(kind) || !kind.IsSatisfiedBy(hasCert, hasApiKey))
        {
            _logger.LogWarning(
                "Machine kind {MachineKind} not satisfied or not enabled (hasCert={HasCert}, hasApiKey={HasApiKey}) for {Url}",
                kind, hasCert, hasApiKey, httpReqData.Url.AbsolutePath);
            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        // The last question, for a machine that is right in everything else: whether the plan of its organization still has
        // its kind, or had it until recently. A 403 that says so, which a stranger never gets.
        try
        {
            await context.InstanceServices.GetRequiredService<IOrganizationPlans>().EnsureMachineWorksAsync(organization, kind, context.CancellationToken);
        }
        catch (AccessDeniedException)
        {
            // A machine of a deleted organization or project doesn't get it either: the deletion revoked it, so it is
            // refused as if it were gone. For every other machine the handler's access check looks at the deletion.
            var deletion = await context.InstanceServices.GetRequiredService<IDeletionStateReader>()
                .GetStateAsync(organization, project, allowCached: true, context.CancellationToken);

            if (!deletion.IsDeleted())
            {
                throw;
            }

            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        // Synthesize claims.
        var claims = new List<Claim>
        {
            new("azp", machineAccessId),
            new("sub", machineAccessId),
        };

        // The credentials carry the stored scopes of the machine, from the same record as its identity. A machine
        // without scopes is refused; each operation checks its own scopes later (HttpRequestDataExtensions).
        var roleClaims = MachineScopeClaims.GetRoleClaims(scopes);

        if (roleClaims.Count == 0)
        {
            await RespondUnauthorizedAsync(context, httpReqData);
            return;
        }

        foreach (var roleClaim in roleClaims)
        {
            claims.Add(new Claim("roles", roleClaim));
        }

        context.Items[FunctionContextItemKeys.CachedClaims] = claims;
        context.Items[FunctionContextItemKeys.MachineIdentity] = machineAccessId;

        // The project the credentials were issued for: the access checks require the route's to be exactly this one
        // (MachineCredentialScope), so the machine never acts under another organization or project.
        context.Items[FunctionContextItemKeys.MachineOrganization] = organization;
        context.Items[FunctionContextItemKeys.MachineProject] = project;

        if (certResult is not null)
        {
            context.Items[FunctionContextItemKeys.PresentingCertificateThumbprint] = certResult.Thumbprint;
        }

        await next(context);
    }

    // The kind the machine was created with. A machine certificate carries it, and with a shared certificate it
    // comes from the API key; null there stays null: the presented credentials can't stand in for it (a
    // CertificateAndApiKey machine sending only its certificate would pass as Certificate, an ApiKey machine
    // sending a shared certificate as CertificateAndApiKey). With an API key alone, a store that does not record
    // the kind leaves the kind the presented credentials form.
    private static MachineCredentialKind? ResolveMachineKind(
        Accessing.Model.ClientCertificateValidationResult? certResult,
        ApiKeyValidationResult? apiKeyResult)
    {
        if (certResult?.Kind == Accessing.Model.ClientCertificateKind.Machine)
        {
            return certResult.CredentialKind;
        }

        if (certResult?.Kind == Accessing.Model.ClientCertificateKind.Shared)
        {
            return apiKeyResult?.CredentialKind;
        }

        return apiKeyResult?.CredentialKind
            ?? (certResult, apiKeyResult) switch
            {
                (not null, not null) => MachineCredentialKind.CertificateAndApiKey,
                (not null, null) => MachineCredentialKind.Certificate,
                _ => MachineCredentialKind.ApiKey,
            };
    }

    private static X509Certificate2? TryExtractCertificate(
        HttpRequestData httpReqData,
        MachineAuthenticationOptions options,
        out bool error)
    {
        error = false;

        if (!options.IsCertificateHeaderFromClientAllowed)
        {
            return null;
        }

        if (!httpReqData.Headers.TryGetValues(options.CertificateHeaderName, out var certValues))
        {
            return null;
        }

        var certValuesList = certValues.ToList();

        if (certValuesList.Count > 1)
        {
            // Reject duplicate certificate headers.
            error = true;
            return null;
        }

        var base64Der = certValuesList[0];

        if (string.IsNullOrWhiteSpace(base64Der))
        {
            return null;
        }

        try
        {
            var certBytes = Convert.FromBase64String(base64Der);
            return X509CertificateLoader.LoadCertificate(certBytes);
        }
        catch
        {
            error = true;
            return null;
        }
    }

    protected virtual void AssignResponse(FunctionContext context, HttpResponseData response)
    {
        context.GetInvocationResult().Value = response;
    }

    private Task RespondUnauthorizedAsync(FunctionContext context, HttpRequestData httpReqData)
    {
        AssignResponse(context, httpReqData.CreateResponse(HttpStatusCode.Unauthorized));
        return Task.CompletedTask;
    }
}
