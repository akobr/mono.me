using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Accessing;

public interface ICertificateRenewalService
{
    // The caller is who renews, the machine itself, for the access audit record of the renewal.
    Task<CertificateRenewalResult> RenewAsync(
        string organization,
        string project,
        string machineAccessId,
        string presentingThumbprint,
        AccessCaller caller);
}
