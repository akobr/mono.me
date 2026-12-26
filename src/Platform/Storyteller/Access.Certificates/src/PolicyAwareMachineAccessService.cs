using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Federation;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

public class PolicyAwareMachineAccessService : IMachineAccessService
{
    public const string CertificateResetNotSupportedMessage = "A Certificate machine has no key to reset: it renews its certificate itself over mTLS, and deleting the machine requests the revocation of its certificate.";

    private readonly ApiKeyMachineAccessService _apiKeyService;
    private readonly CertificateMachineAccessService _certificateService;
    private readonly IMachineAuthenticationPolicyStore _policyStore;
    private readonly IOptions<MachineAuthenticationOptions> _options;
    private readonly ILogger<PolicyAwareMachineAccessService> _logger;
    private readonly IIdentityProviderMachineAccessService? _identityProviderService;
    private readonly IFederatedMachineAccessService? _federatedService;

    public PolicyAwareMachineAccessService(
        ApiKeyMachineAccessService apiKeyService,
        CertificateMachineAccessService certificateService,
        IMachineAuthenticationPolicyStore policyStore,
        IOptions<MachineAuthenticationOptions> options,
        ILogger<PolicyAwareMachineAccessService> logger,
        IIdentityProviderMachineAccessService? identityProviderService = null,
        IFederatedMachineAccessService? federatedService = null)
    {
        _apiKeyService = apiKeyService;
        _certificateService = certificateService;
        _policyStore = policyStore;
        _options = options;
        _logger = logger;
        _identityProviderService = identityProviderService;
        _federatedService = federatedService;
    }

    // The machine picks one of the kinds its project enables (the project default when it names none).
    // A certificate gets the requested lifetime, else the project default. A CertificateAndApiKey machine
    // that uses a shared certificate gets no certificate of its own, so no lifetime either.
    // Only a Federated machine has federation rules.
    public async Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model)
    {
        var policy = await _policyStore.GetEffectiveAsync(model.Organization, model.Project, _options.Value);

        // A project whose kinds are all turned off by the deployment has no default kind either.
        var credentialKind = model.CredentialKind ?? policy.CredentialKind ?? throw new MachineAccessNotSupportedException(
            $"The project {model.Organization}.{model.Project} enables no machine credential kind that this deployment offers.");

        if (!policy.IsEnabled(credentialKind))
        {
            throw new MachineAccessNotSupportedException(
                $"The credential kind {credentialKind} is not enabled in the project {model.Organization}.{model.Project}.");
        }

        var usesSharedCertificate = model.UseSharedCertificate == true;

        if (usesSharedCertificate && credentialKind != MachineCredentialKind.CertificateAndApiKey)
        {
            throw new MachineAccessNotSupportedException(
                $"Only {MachineCredentialKind.CertificateAndApiKey} machines can use a shared certificate, not {credentialKind}.");
        }

        if (credentialKind != MachineCredentialKind.Federated && model.FederationRules is { Count: > 0 })
        {
            throw new InvalidInputException(FederationValidation.RulesOnOtherKindMessage, ErrorCodes.MachineNotFederated);
        }

        model = model with
        {
            CredentialKind = credentialKind,
            CertificateLifetimeDays = credentialKind.IssuesCertificate() && !usesSharedCertificate
                ? model.CertificateLifetimeDays ?? policy.CertificateLifetimeDays
                : null,
            UseSharedCertificate = usesSharedCertificate,
            FederationRules = credentialKind == MachineCredentialKind.Federated ? model.FederationRules : null,
        };

        return credentialKind switch
        {
            MachineCredentialKind.ApiKey => await CreateApiKeyOnlyAsync(model),
            MachineCredentialKind.Certificate => await CreateCertificateOnlyAsync(model),
            MachineCredentialKind.CertificateAndApiKey => await CreateCertificateAndApiKeyAsync(model),
            MachineCredentialKind.ClientCredentials => await CreateClientCredentialsAsync(model),
            MachineCredentialKind.Federated => await CreateFederatedAsync(model),
            _ => throw new InvalidOperationException($"Unknown credential kind: {credentialKind}"),
        };
    }

    public async Task<MachineAccess> ExtendMachineAccessAsync(MachineAccess existingAccess, MachineAccessCreate model)
    {
        return await _certificateService.ExtendWithCertificateAsync(existingAccess, model);
    }

    public async Task<string?> ResetMachineAccessAsync(string objectId, string organization, string project)
    {
        // Reset delegates to the API key service for the key portion.
        return await _apiKeyService.ResetMachineAccessAsync(objectId, organization, project);
    }

    // The kind is not known here, so both halves go.
    public async Task<bool> DeleteMachineAccessAsync(string objectId, string organization, string project)
    {
        return await DeleteApiKeyAndCertificateAsync(objectId, organization, project);
    }

    // Routed by the kind the access was created with: the project policy may have changed since.
    // A Federated machine never reaches the API key or certificate services. A Certificate machine has no key,
    // so it is refused before the API key service, which would find no hash.
    public async Task<string?> ResetMachineAccessAsync(MachineAccess existingAccess, string organization, string project)
    {
        return existingAccess.CredentialKind switch
        {
            MachineCredentialKind.ClientCredentials => await RequireIdentityProviderService().ResetMachineAccessAsync(existingAccess, organization, project),
            MachineCredentialKind.Federated => await RequireFederatedService().ResetMachineAccessAsync(existingAccess, organization, project),
            MachineCredentialKind.Certificate => throw new MachineAccessNotSupportedException(CertificateResetNotSupportedMessage),
            _ => await ResetMachineAccessAsync(existingAccess.Id, organization, project),
        };
    }

    // Routed by the kind too. Whatever cannot be removed throws: the caller then keeps the machine, so its delete can be
    // repeated. A machine deleted with its certificate still valid could not be found again to revoke it.
    // A shared certificate belongs to the project, so it stays. A Federated machine has nothing outside its document, so
    // it can be deleted even after federation was switched off.
    public async Task<bool> DeleteMachineAccessAsync(MachineAccess existingAccess, string organization, string project)
    {
        return existingAccess.CredentialKind switch
        {
            MachineCredentialKind.ApiKey => await _apiKeyService.DeleteMachineAccessAsync(existingAccess.Id, organization, project),
            MachineCredentialKind.Certificate => await RevokeCertificateAsync(existingAccess.Id, organization, project),
            MachineCredentialKind.CertificateAndApiKey when existingAccess.UsesSharedCertificate => await _apiKeyService.DeleteMachineAccessAsync(existingAccess.Id, organization, project),
            MachineCredentialKind.CertificateAndApiKey => await DeleteApiKeyAndCertificateAsync(existingAccess.Id, organization, project),
            MachineCredentialKind.ClientCredentials => await RequireIdentityProviderService().DeleteMachineAccessAsync(existingAccess, organization, project),
            MachineCredentialKind.Federated => _federatedService is null
                || await _federatedService.DeleteMachineAccessAsync(existingAccess, organization, project),
            _ => throw new InvalidOperationException($"Unknown credential kind: {existingAccess.CredentialKind}"),
        };
    }

    // The key first: a reset relies on it, and a machine without its key can no longer sign in, whatever happens to its
    // certificate. The certificate is revoked even when the key was already gone, so a repeated delete finishes.
    private async Task<bool> DeleteApiKeyAndCertificateAsync(string id, string organization, string project)
    {
        var apiKeyDeleted = await _apiKeyService.DeleteMachineAccessAsync(id, organization, project);
        await RevokeCertificateAsync(id, organization, project);
        return apiKeyDeleted;
    }

    // Logged here as well as thrown: the cleanup of a failed creation swallows the exception. A machine without a
    // certificate record is no failure.
    private async Task<bool> RevokeCertificateAsync(string id, string organization, string project)
    {
        try
        {
            await _certificateService.RevokeCertificateAsync(organization, project, id);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to revoke certificate for {ObjectId}", id);
            throw;
        }
    }

    private IIdentityProviderMachineAccessService RequireIdentityProviderService()
    {
        return _identityProviderService
            ?? throw new FeatureNotConfiguredException("ClientCredentials machine access is not configured for this deployment.", ErrorCodes.MachineAccessNotConfigured);
    }

    private IFederatedMachineAccessService RequireFederatedService()
    {
        return _federatedService
            ?? throw new FeatureNotConfiguredException("Federated machine access is not configured for this deployment.", ErrorCodes.MachineAccessNotConfigured);
    }

    private async Task<MachineAccess> CreateFederatedAsync(MachineAccessCreate model)
    {
        var result = await RequireFederatedService().CreateMachineAccessAsync(model);
        return result with { CredentialKind = MachineCredentialKind.Federated };
    }

    private async Task<MachineAccess> CreateClientCredentialsAsync(MachineAccessCreate model)
    {
        var result = await RequireIdentityProviderService().CreateMachineAccessAsync(model);
        return result with { CredentialKind = MachineCredentialKind.ClientCredentials };
    }

    private async Task<MachineAccess> CreateApiKeyOnlyAsync(MachineAccessCreate model)
    {
        var result = await _apiKeyService.CreateMachineAccessAsync(model);
        return result with { CredentialKind = MachineCredentialKind.ApiKey };
    }

    private async Task<MachineAccess> CreateCertificateOnlyAsync(MachineAccessCreate model)
    {
        return await _certificateService.CreateCertificateAsync(model);
    }

    private async Task<MachineAccess> CreateCertificateAndApiKeyAsync(MachineAccessCreate model)
    {
        // Phase 1: Create API key machine access.
        var apiKeyAccess = await _apiKeyService.CreateMachineAccessAsync(model);

        if (model.UseSharedCertificate == true)
        {
            // The certificate half is a shared certificate of the project, so none is issued for the machine.
            return apiKeyAccess with
            {
                CredentialKind = MachineCredentialKind.CertificateAndApiKey,
                UsesSharedCertificate = true,
            };
        }

        try
        {
            // Phase 2: Extend with certificate.
            var combined = await _certificateService.ExtendWithCertificateAsync(apiKeyAccess, model);
            return combined;
        }
        catch
        {
            // Compensation: roll back the API key.
            try
            {
                await _apiKeyService.DeleteMachineAccessAsync(apiKeyAccess.Id, model.Organization, model.Project);
            }
            catch (Exception compensationEx)
            {
                _logger.LogError(compensationEx, "Failed to compensate API key creation for {Id}", apiKeyAccess.Id);
            }

            throw;
        }
    }
}
