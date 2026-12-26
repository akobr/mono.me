using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// The authority of the local kinds: its private key is in the store without a password, so whoever reads the store can
// sign as the authority. For development only; CertificateAuthorityOptionsValidator refuses it elsewhere.
public class LocalCertificateAuthorityProvider : CertificateAuthorityProvider
{
    private const string Version = "1";

    private readonly ICertificateAuthorityStore _store;
    private readonly ILogger<LocalCertificateAuthorityProvider> _logger;

    public LocalCertificateAuthorityProvider(
        ICertificateAuthorityStore store,
        IOptions<MachineAuthenticationOptions> options,
        ILogger<LocalCertificateAuthorityProvider> logger,
        TimeProvider? timeProvider = null)
        : base(CertificateAuthorityKind.Cosmos, store, options, logger, timeProvider)
    {
        _store = store;
        _logger = logger;
    }

    protected override async Task<CertificateAuthorityMaterial?> LoadAsync()
    {
        var pkcs12 = await _store.GetActivePkcs12Async();
        return pkcs12 is null ? null : LoadFromPkcs12(pkcs12);
    }

    protected override async Task<CertificateAuthorityMaterial> CreateAsync()
    {
        using var caKey = RSA.Create(4096);

        var request = new CertificateRequest(
                CertificateAuthorityRequests.GetSubject(Options),
                caKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1)
            .AddAuthorityExtensions();

        var notBefore = DateTimeOffset.UtcNow;
        using var caCert = request.CreateSelfSigned(notBefore, notBefore.AddYears(Options.CaLifetimeYears));

        var pkcs12 = caCert.Export(X509ContentType.Pkcs12);
        await _store.StorePkcs12Async(pkcs12, Version);

        // The stored one is the authority: another instance may have stored its own first.
        var material = LoadFromPkcs12(await _store.GetActivePkcs12Async() ?? pkcs12);

        _logger.LogInformation(
            "Local machine certificate authority created: {Subject}, valid until {NotAfter}",
            material.Certificate.Subject,
            material.Certificate.NotAfter);

        return material;
    }

    private static CertificateAuthorityMaterial LoadFromPkcs12(byte[] pkcs12)
    {
        var certificate = X509CertificateLoader.LoadPkcs12(
            pkcs12,
            null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
        var generator = X509SignatureGenerator.CreateForRSA(certificate.GetRSAPrivateKey()!, RSASignaturePadding.Pkcs1);
        return new CertificateAuthorityMaterial(certificate, generator);
    }
}
