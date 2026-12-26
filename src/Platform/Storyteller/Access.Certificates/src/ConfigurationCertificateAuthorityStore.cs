using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller;

// The store of a host without a database (tests): the authorities of this process, by version.
public class ConfigurationCertificateAuthorityStore : ICertificateAuthorityStore
{
    private readonly Lock _lock = new();
    private readonly List<CertificateAuthorityRecord> _records = [];

    public async Task<byte[]?> GetActivePkcs12Async()
    {
        var record = await GetActiveRecordAsync(CertificateAuthorityKind.Cosmos);
        return record?.Pkcs12Data;
    }

    public Task StorePkcs12Async(byte[] pkcs12, string version)
    {
        using var certificate = X509CertificateLoader.LoadPkcs12(pkcs12, null);
        Add(new CertificateAuthorityRecord(certificate.RawData, pkcs12, null, version));
        return Task.CompletedTask;
    }

    public Task<CertificateAuthorityRecord?> GetActiveRecordAsync(CertificateAuthorityKind kind)
    {
        lock (_lock)
        {
            return Task.FromResult(_records.LastOrDefault(record => record.BelongsTo(kind)));
        }
    }

    public Task StoreCertificateAsync(byte[] certificateData, string version, string? keyVaultKeyIdentifier)
    {
        Add(new CertificateAuthorityRecord(certificateData, null, keyVaultKeyIdentifier, version));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<X509Certificate2>> GetAllCertificatesAsync(CertificateAuthorityKind kind)
    {
        lock (_lock)
        {
            IReadOnlyList<X509Certificate2> certificates = _records
                .Where(record => record.BelongsTo(kind))
                .Select(record => X509CertificateLoader.LoadCertificate(record.CertificateData))
                .Where(certificate => certificate.NotAfter.ToUniversalTime() > DateTime.UtcNow)
                .Reverse()
                .ToList();
            return Task.FromResult(certificates);
        }
    }

    private void Add(CertificateAuthorityRecord record)
    {
        lock (_lock)
        {
            if (_records.All(stored => stored.Version != record.Version))
            {
                _records.Add(record);
            }
        }
    }
}
