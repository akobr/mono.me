using System.Collections.Concurrent;
using System.Security.Cryptography;
using Azure;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;

// A vault in memory: it makes key versions, signs with them, and records what was created and disabled.
internal sealed class FakeVault : KeyClient
{
    private static readonly Uri Address = new("https://vault.test/");

    private readonly ConcurrentDictionary<string, RSA> _keys = new();

    public ConcurrentQueue<CreateRsaKeyOptions> Requests { get; } = new();

    public ConcurrentQueue<Uri> Created { get; } = new();

    public ConcurrentQueue<Uri> Disabled { get; } = new();

    public Exception? UpdateFailure { get; set; }

    public override Task<Response<KeyVaultKey>> CreateRsaKeyAsync(CreateRsaKeyOptions rsaKeyOptions, CancellationToken cancellationToken = default)
    {
        var version = Guid.NewGuid().ToString("N");
        var id = new Uri(Address, $"keys/{rsaKeyOptions.Name}/{version}");

        // Smaller than the requested key, which only makes the tests slow.
        var rsa = RSA.Create(2048);
        _keys[version] = rsa;
        Requests.Enqueue(rsaKeyOptions);
        Created.Enqueue(id);

        var properties = KeyModelFactory.KeyProperties(id, Address, rsaKeyOptions.Name, version);
        var key = KeyModelFactory.KeyVaultKey(properties, new JsonWebKey(rsa, includePrivateParameters: false));
        return Task.FromResult(Response.FromValue(key, null!));
    }

    public override Task<Response<KeyVaultKey>> UpdateKeyPropertiesAsync(
        KeyProperties properties,
        IEnumerable<KeyOperation>? keyOperations = null,
        CancellationToken cancellationToken = default)
    {
        if (UpdateFailure is not null)
        {
            throw UpdateFailure;
        }

        properties.Enabled.ShouldBe(false);
        Disabled.Enqueue(properties.Id);
        return Task.FromResult(Response.FromValue(KeyModelFactory.KeyVaultKey(properties, null!), null!));
    }

    public override CryptographyClient GetCryptographyClient(string keyName, string? keyVersion = null)
    {
        return new FakeCryptographyClient(_keys[keyVersion!]);
    }

    private sealed class FakeCryptographyClient(RSA rsa) : CryptographyClient
    {
        public override SignResult Sign(SignatureAlgorithm algorithm, byte[] digest, CancellationToken cancellationToken = default)
        {
            var hash = algorithm.ToString() switch
            {
                "RS256" => HashAlgorithmName.SHA256,
                "RS384" => HashAlgorithmName.SHA384,
                "RS512" => HashAlgorithmName.SHA512,
                _ => throw new NotSupportedException(algorithm.ToString()),
            };

            return CryptographyModelFactory.SignResult(
                signature: rsa.SignHash(digest, hash, RSASignaturePadding.Pkcs1),
                algorithm: algorithm);
        }
    }
}
