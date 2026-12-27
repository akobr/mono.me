using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Features;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller;

public class SharedCertificateService
{
    private readonly IClientCertificateAuthority _authority;
    private readonly ISharedCertificateStore _store;
    private readonly IMachineAuthenticationPolicyStore _policyStore;
    private readonly IDeploymentAvailability _availability;
    private readonly IOrganizationPlans _plans;
    private readonly ILogger<SharedCertificateService> _logger;

    public SharedCertificateService(
        IClientCertificateAuthority authority,
        ISharedCertificateStore store,
        IMachineAuthenticationPolicyStore policyStore,
        IDeploymentAvailability availability,
        IOrganizationPlans plans,
        ILogger<SharedCertificateService> logger)
    {
        _authority = authority;
        _store = store;
        _policyStore = policyStore;
        _availability = availability;
        _plans = plans;
        _logger = logger;
    }

    // Shared certificates follow CertificateAndApiKey: FeatureNotOffered when the deployment turned it off, FeatureNotInPlan
    // when the plan of the organization doesn't include it, and MachineAccessNotSupportedException when the project does
    // not enable it. Listing and revoking stay open, to clean up.
    // IssueAsync checks it too.
    public async Task EnsureIssuableAsync(string organization, string project)
    {
        await _availability.EnsureOfferedAsync(MachineCredentialKind.CertificateAndApiKey);
        await _plans.EnsureIncludedAsync(organization, MachineCredentialKind.CertificateAndApiKey);
        var policy = await _policyStore.GetEffectiveAsync(organization, project, _availability.Current.MachineAuthentication);

        if (!policy.AllowsSharedCertificates())
        {
            throw new MachineAccessNotSupportedException(
                $"The project {organization}.{project} does not enable {MachineCredentialKind.CertificateAndApiKey}, which shared certificates belong to.");
        }
    }

    public async Task<SharedCertificate> IssueAsync(
        string organization,
        string project,
        string label,
        int? requestedLifetimeDays,
        AccessCaller caller)
    {
        var opts = _availability.Current.MachineAuthentication;
        await EnsureIssuableAsync(organization, project);

        var lifetimeDays = Math.Clamp(
            requestedLifetimeDays ?? opts.CertificateLifetimeDays,
            opts.MinCertificateLifetimeDays,
            opts.MaxCertificateLifetimeDays);

        // Enforce label uniqueness by appending timestamp on duplicate.
        if (await _store.LabelExistsAsync(organization, project, label))
        {
            label = $"{label}-{DateTimeOffset.UtcNow:yyyy-MM-dd-HH-mm-ss}";
            _logger.LogInformation("Duplicate shared certificate label; disambiguated to {Label}", label);
        }

        var issued = await _authority.IssueSharedCertificateAsync(organization, project, label, lifetimeDays);

        var certificate = new SharedCertificate
        {
            Thumbprint = issued.Thumbprint,
            Label = label,
            NotBefore = issued.NotBefore,
            NotAfter = issued.NotAfter,
            Certificate = Convert.ToBase64String(issued.Pkcs12),
            CertificatePassword = issued.Password,
        };

        await _store.StoreAsync(organization, project, certificate, caller);

        _logger.LogInformation(
            "Shared certificate issued for {Organization}/{Project} label={Label} thumbprint={Thumbprint}",
            organization,
            project,
            label,
            issued.Thumbprint);

        return certificate;
    }

    public async Task<IReadOnlyList<SharedCertificate>> ListAsync(string organization, string project)
    {
        return await _store.ListAsync(organization, project);
    }

    public async Task<bool> RevokeAsync(string organization, string project, string thumbprint, AccessCaller caller)
    {
        var result = await _store.RevokeAsync(organization, project, thumbprint, caller);

        if (result)
        {
            _logger.LogInformation(
                "Shared certificate revoked: {Organization}/{Project} thumbprint={Thumbprint}",
                organization,
                project,
                thumbprint);
        }

        return result;
    }
}
