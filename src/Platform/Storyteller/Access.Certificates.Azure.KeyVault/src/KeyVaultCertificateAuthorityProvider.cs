using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Azure.Security.KeyVault.Keys;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// The authority whose private key a vault holds and signs with. The store has only its certificate and the identifier
// of the key version.
public class KeyVaultCertificateAuthorityProvider : CertificateAuthorityProvider
{
    // One id per generation, so of the instances that create the first authority at once only one stores its own.
    // Not the "1" of the local authority, which can be stored next to it.
    public const string FirstVersion = "kv.1";

    private const int KeySizeInBits = 4096;

    private readonly KeyClient _keyClient;
    private readonly ICertificateAuthorityStore _store;
    private readonly KeyVaultCertificateAuthorityOptions _keyVaultOptions;
    private readonly ILogger<KeyVaultCertificateAuthorityProvider> _logger;

    public KeyVaultCertificateAuthorityProvider(
        KeyClient keyClient,
        ICertificateAuthorityStore store,
        IOptions<MachineAuthenticationOptions> options,
        IOptions<KeyVaultCertificateAuthorityOptions> keyVaultOptions,
        ILogger<KeyVaultCertificateAuthorityProvider> logger)
        : base(CertificateAuthorityKind.KeyVault, store, options, logger)
    {
        _keyClient = keyClient;
        _store = store;
        _keyVaultOptions = keyVaultOptions.Value;
        _logger = logger;
    }

    protected override async Task<CertificateAuthorityMaterial?> LoadAsync()
    {
        var record = await _store.GetActiveRecordAsync(CertificateAuthorityKind.KeyVault);
        return record is null ? null : LoadFromRecord(record);
    }

    protected override async Task<CertificateAuthorityMaterial> CreateAsync()
    {
        // A new version when the key exists already.
        var key = await CreateKeyAsync();
        CertificateAuthorityRecord stored;

        try
        {
            await _store.StoreCertificateAsync(SignOwnCertificate(key), FirstVersion, key.Id.ToString());
            stored = await _store.GetActiveRecordAsync(CertificateAuthorityKind.KeyVault)
                ?? throw new InvalidOperationException(
                    $"The machine certificate authority was not found after it was stored with the version {FirstVersion}.");
        }
        catch (Exception exception)
        {
            // The key version stays enabled: a store that failed or timed out may still have kept the certificate.
            _logger.LogWarning(
                exception,
                "The machine certificate authority could not be created. The key version {KeyId} may be unused; the next certificate tries again",
                key.Id);
            throw;
        }

        // The key tells whose authority it is. A conflict doesn't: the client of the database repeats a create whose
        // answer was lost, and the repeated one conflicts with the instance's own record.
        if (IsKey(stored, key))
        {
            _logger.LogInformation("Machine certificate authority created with the Key Vault key {KeyId}", key.Id);
        }
        else
        {
            _logger.LogInformation(
                "Another instance created the machine certificate authority first, with the Key Vault key {KeyId}",
                stored.KeyVaultKeyIdentifier);
            await DisableKeyAsync(key);
        }

        return LoadFromRecord(stored);
    }

    private static bool IsKey(CertificateAuthorityRecord record, KeyVaultKey key)
    {
        return Uri.TryCreate(record.KeyVaultKeyIdentifier, UriKind.Absolute, out var identifier) && identifier == key.Id;
    }

    private async Task<KeyVaultKey> CreateKeyAsync()
    {
        var options = new CreateRsaKeyOptions(_keyVaultOptions.KeyName)
        {
            KeySize = KeySizeInBits,
            Exportable = false,
            KeyOperations = { KeyOperation.Sign, KeyOperation.Verify },
        };

        var response = await _keyClient.CreateRsaKeyAsync(options);
        return response.Value;
    }

    private byte[] SignOwnCertificate(KeyVaultKey key)
    {
        using var rsa = key.Key.ToRSA();
        var publicKey = PublicKey.CreateFromSubjectPublicKeyInfo(rsa.ExportSubjectPublicKeyInfo(), out _);
        var generator = CreateSignatureGenerator(key.Name, key.Properties.Version, publicKey);

        var subject = CertificateAuthorityRequests.GetSubject(Options);
        var request = new CertificateRequest(subject, publicKey, HashAlgorithmName.SHA256).AddAuthorityExtensions();

        var notBefore = DateTimeOffset.UtcNow;
        using var certificate = request.Create(
            subject,
            generator,
            notBefore,
            notBefore.AddYears(Options.CaLifetimeYears),
            RandomNumberGenerator.GetBytes(16));

        return certificate.RawData;
    }

    private CertificateAuthorityMaterial LoadFromRecord(CertificateAuthorityRecord record)
    {
        var certificate = X509CertificateLoader.LoadCertificate(record.CertificateData);
        var identifier = new KeyVaultKeyIdentifier(new Uri(record.KeyVaultKeyIdentifier!));

        return new CertificateAuthorityMaterial(
            certificate,
            CreateSignatureGenerator(identifier.Name, identifier.Version, certificate.PublicKey));
    }

    private KeyVaultSignatureGenerator CreateSignatureGenerator(string keyName, string keyVersion, PublicKey publicKey)
    {
        return new KeyVaultSignatureGenerator(_keyClient.GetCryptographyClient(keyName, keyVersion), publicKey);
    }

    // Best effort: nothing trusts the key version, so one that stays enabled is only untidy.
    private async Task DisableKeyAsync(KeyVaultKey key)
    {
        try
        {
            await _keyClient.UpdateKeyPropertiesAsync(new KeyProperties(key.Id) { Enabled = false });
            _logger.LogInformation("The unused key version {KeyId} was disabled", key.Id);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The unused key version {KeyId} could not be disabled", key.Id);
        }
    }
}
