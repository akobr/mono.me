using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using Azure.Security.KeyVault.Keys;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;

public class KeyVaultSignatureGeneratorTests
{
    private readonly FakeVault _vault = new();

    public static TheoryData<string> Hashes => ["SHA256", "SHA384", "SHA512"];

    [Theory]
    [MemberData(nameof(Hashes))]
    public async Task TheAlgorithmIdentifier_IsTheOneOfDotNet(string hash)
    {
        using var rsa = RSA.Create(2048);
        var expected = X509SignatureGenerator.CreateForRSA(rsa, RSASignaturePadding.Pkcs1)
            .GetSignatureAlgorithmIdentifier(new HashAlgorithmName(hash));
        var (generator, _) = await CreateGeneratorAsync();

        generator.GetSignatureAlgorithmIdentifier(new HashAlgorithmName(hash)).ShouldBe(expected);
    }

    [Fact]
    public async Task TheAlgorithmIdentifier_IsACopyForEveryCaller()
    {
        var (generator, _) = await CreateGeneratorAsync();
        var first = generator.GetSignatureAlgorithmIdentifier(HashAlgorithmName.SHA256);
        var expected = first.ToArray();

        Array.Clear(first);

        generator.GetSignatureAlgorithmIdentifier(HashAlgorithmName.SHA256).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(Hashes))]
    public async Task ASignature_IsVerifiedWithThePublicKey(string hash)
    {
        var (generator, publicKey) = await CreateGeneratorAsync();
        byte[] data = [1, 2, 3];

        var signature = generator.SignData(data, new HashAlgorithmName(hash));

        using var rsa = publicKey.GetRSAPublicKey()!;
        rsa.VerifyData(data, signature, new HashAlgorithmName(hash), RSASignaturePadding.Pkcs1).ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherHash_IsRefused()
    {
        var (generator, _) = await CreateGeneratorAsync();

        Should.Throw<ArgumentException>(() => generator.GetSignatureAlgorithmIdentifier(HashAlgorithmName.SHA1));
        Should.Throw<ArgumentException>(() => generator.SignData([1], HashAlgorithmName.SHA1));
    }

    // The whole way: the authority signs its own certificate and a machine's through the vault.
    [Fact]
    public async Task AMachineCertificate_ChainsToTheAuthority()
    {
        var options = Options.Create(new MachineAuthenticationOptions { TrustDomain = "test.platform" });
        var provider = new KeyVaultCertificateAuthorityProvider(
            _vault,
            new ConfigurationCertificateAuthorityStore(),
            options,
            Options.Create(new KeyVaultCertificateAuthorityOptions()),
            NullLogger<KeyVaultCertificateAuthorityProvider>.Instance);
        var authority = new LocalCertificateAuthority(provider, options, NullLogger<LocalCertificateAuthority>.Instance);

        var issued = await authority.IssueCertificateAsync("acme", "billing", "machine-1", 30);

        using var certificate = X509CertificateLoader.LoadPkcs12(issued.Pkcs12, issued.Password);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.CustomTrustStore.AddRange((await provider.GetTrustedAsync()).ToArray());
        chain.Build(certificate).ShouldBeTrue(string.Join(", ", chain.ChainStatus.Select(status => status.StatusInformation)));
    }

    private async Task<(KeyVaultSignatureGenerator Generator, PublicKey PublicKey)> CreateGeneratorAsync()
    {
        var key = (await _vault.CreateRsaKeyAsync(new CreateRsaKeyOptions("ca"))).Value;
        using var rsa = key.Key.ToRSA();
        var publicKey = PublicKey.CreateFromSubjectPublicKeyInfo(rsa.ExportSubjectPublicKeyInfo(), out _);
        return (new KeyVaultSignatureGenerator(_vault.GetCryptographyClient(key.Name, key.Properties.Version), publicKey), publicKey);
    }
}
