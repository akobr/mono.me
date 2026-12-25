using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Accessing;

public interface ICertificateAuthorityProvider
{
    // The authority to sign with. The first call of a deployment creates it, so only issuing a certificate may call this.
    Task<CertificateAuthorityMaterial> GetActiveAsync();

    // The authority that exists, or null. Never creates one.
    Task<CertificateAuthorityMaterial?> FindActiveAsync();

    // The certificates a client certificate may chain to. Empty while there is no authority; never creates one.
    Task<IReadOnlyList<X509Certificate2>> GetTrustedAsync();
}
