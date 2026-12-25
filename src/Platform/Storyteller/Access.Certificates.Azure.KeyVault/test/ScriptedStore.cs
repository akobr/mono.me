using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;

// One instance's view of the shared store, with a hook around its creates and its reads.
internal sealed class ScriptedStore(ICertificateAuthorityStore inner) : ICertificateAuthorityStore
{
    public Func<Func<Task>, Task> OnStore { get; set; } = store => store();

    public Exception? ReadFailure { get; set; }

    public Task<byte[]?> GetActivePkcs12Async()
    {
        return inner.GetActivePkcs12Async();
    }

    public Task StorePkcs12Async(byte[] pkcs12, string version)
    {
        return inner.StorePkcs12Async(pkcs12, version);
    }

    public Task<CertificateAuthorityRecord?> GetActiveRecordAsync(CertificateAuthorityKind kind)
    {
        return ReadFailure is null ? inner.GetActiveRecordAsync(kind) : Task.FromException<CertificateAuthorityRecord?>(ReadFailure);
    }

    public Task StoreCertificateAsync(byte[] certificateData, string version, string? keyVaultKeyIdentifier)
    {
        return OnStore(() => inner.StoreCertificateAsync(certificateData, version, keyVaultKeyIdentifier));
    }

    public Task<IReadOnlyList<X509Certificate2>> GetAllCertificatesAsync(CertificateAuthorityKind kind)
    {
        return inner.GetAllCertificatesAsync(kind);
    }
}
