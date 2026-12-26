using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// Issues the certificates of new machines. It stores nothing: the caller writes what it returns to the machine document,
// which alone decides what the certificate may do, so a creation that fails leaves no certificate that signs in.
public class CertificateMachineAccessService
{
    private readonly IClientCertificateAuthority _authority;
    private readonly IOptions<MachineAuthenticationOptions> _options;

    public CertificateMachineAccessService(
        IClientCertificateAuthority authority,
        IOptions<MachineAuthenticationOptions> options)
    {
        _authority = authority;
        _options = options;
    }

    public Task<MachineAccess> CreateCertificateAsync(MachineAccessCreate model)
    {
        var id = Guid.NewGuid().ToString("D");
        var machine = new MachineAccess
        {
            Id = id,
            ObjectId = id,
            AccessKey = string.Empty,
            Scopes = model.Scopes ?? [],
            AnnotationKey = model.AnnotationKey,
        };

        return IssueAsync(machine, model, MachineCredentialKind.Certificate);
    }

    // The result keeps what the API key half set, Scopes included.
    public Task<MachineAccess> ExtendWithCertificateAsync(MachineAccess existingAccess, MachineAccessCreate model)
    {
        return IssueAsync(existingAccess, model, MachineCredentialKind.CertificateAndApiKey);
    }

    private static int ResolveLifetimeDays(int? requestedLifetime, MachineAuthenticationOptions opts)
    {
        var days = requestedLifetime ?? opts.CertificateLifetimeDays;
        return Math.Clamp(days, opts.MinCertificateLifetimeDays, opts.MaxCertificateLifetimeDays);
    }

    private async Task<MachineAccess> IssueAsync(MachineAccess machine, MachineAccessCreate model, MachineCredentialKind credentialKind)
    {
        var lifetimeDays = ResolveLifetimeDays(model.CertificateLifetimeDays, _options.Value);
        var issued = await _authority.IssueCertificateAsync(
            model.Organization, model.Project, machine.Id, lifetimeDays);

        return machine with
        {
            CredentialKind = credentialKind,
            Certificate = Convert.ToBase64String(issued.Pkcs12),
            CertificatePassword = issued.Password,
            CertificateThumbprint = issued.Thumbprint,
            CertificateSerialNumber = issued.SerialNumber,
            CertificateLifetimeDays = lifetimeDays,
            CertificateNotBefore = issued.NotBefore,
            CertificateNotAfter = issued.NotAfter,
        };
    }
}
