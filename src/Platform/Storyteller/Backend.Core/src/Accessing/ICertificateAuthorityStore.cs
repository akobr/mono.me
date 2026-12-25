using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Accessing;

// The stored certificate authorities. A read takes the kind of the deployment and answers only what belongs to it
// (CertificateAuthorityRecord.BelongsTo), so an authority left from another kind is neither used nor trusted.
public interface ICertificateAuthorityStore
{
    // The PKCS#12 of the newest active local authority, or null.
    Task<byte[]?> GetActivePkcs12Async();

    // Stores a local authority. An authority that is already stored with this version stays as it is.
    Task StorePkcs12Async(byte[] pkcs12, string version);

    // The newest active authority of the kind, or null.
    Task<CertificateAuthorityRecord?> GetActiveRecordAsync(CertificateAuthorityKind kind);

    // Stores an authority whose key is in a vault. An authority that is already stored with this version stays as it is,
    // so read the active one back to learn which of them it is.
    Task StoreCertificateAsync(byte[] certificateData, string version, string? keyVaultKeyIdentifier);

    // The certificates of every authority of the kind that has not expired.
    Task<IReadOnlyList<X509Certificate2>> GetAllCertificatesAsync(CertificateAuthorityKind kind);
}
