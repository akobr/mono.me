using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace _42.Platform.Storyteller;

/// <summary>
/// An <see cref="X509SignatureGenerator"/> that delegates signing to Azure Key Vault
/// via <see cref="CryptographyClient"/>. The private key never leaves the vault.
/// <para>
/// This generator must only be used on the issuance/renewal path — never on the
/// request validation hot path. The validator uses only the CA's cached public
/// certificate.
/// </para>
/// </summary>
public class KeyVaultSignatureGenerator : X509SignatureGenerator
{
    // The AlgorithmIdentifier of RSA PKCS#1 with each hash the vault signs (RFC 4055, section 5).
    private static readonly byte[] Sha256WithRsa = EncodeAlgorithmIdentifier("1.2.840.113549.1.1.11");
    private static readonly byte[] Sha384WithRsa = EncodeAlgorithmIdentifier("1.2.840.113549.1.1.12");
    private static readonly byte[] Sha512WithRsa = EncodeAlgorithmIdentifier("1.2.840.113549.1.1.13");

    private readonly CryptographyClient _cryptoClient;
    private readonly PublicKey _publicKey;

    public KeyVaultSignatureGenerator(CryptographyClient cryptoClient, PublicKey publicKey)
    {
        _cryptoClient = cryptoClient ?? throw new ArgumentNullException(nameof(cryptoClient));
        _publicKey = publicKey ?? throw new ArgumentNullException(nameof(publicKey));
    }

    /// <summary>
    /// Returns the DER-encoded <c>AlgorithmIdentifier</c> of RSA PKCS#1 with the given hash, as a copy the caller may change.
    /// </summary>
    public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm)
    {
        var identifier = hashAlgorithm.Name switch
        {
            "SHA256" => Sha256WithRsa,
            "SHA384" => Sha384WithRsa,
            "SHA512" => Sha512WithRsa,
            _ => throw CreateUnsupportedHashException(hashAlgorithm),
        };

        return (byte[])identifier.Clone();
    }

    /// <summary>
    /// Hashes <paramref name="data"/> locally, then calls <see cref="CryptographyClient.Sign"/>
    /// synchronously. This is a blocking network call, acceptable only on the issuance path.
    /// </summary>
    public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm)
    {
        var algorithm = hashAlgorithm.Name switch
        {
            "SHA256" => SignatureAlgorithm.RS256,
            "SHA384" => SignatureAlgorithm.RS384,
            "SHA512" => SignatureAlgorithm.RS512,
            _ => throw CreateUnsupportedHashException(hashAlgorithm),
        };

        var digest = CryptographicOperations.HashData(hashAlgorithm, data);
        var result = _cryptoClient.Sign(algorithm, digest);
        return result.Signature;
    }

    protected override PublicKey BuildPublicKey()
    {
        return _publicKey;
    }

    // SEQUENCE { algorithm OBJECT IDENTIFIER, parameters NULL }
    private static byte[] EncodeAlgorithmIdentifier(string objectIdentifier)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);

        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(objectIdentifier);
            writer.WriteNull();
        }

        return writer.Encode();
    }

    private static ArgumentException CreateUnsupportedHashException(HashAlgorithmName hashAlgorithm)
    {
        return new ArgumentException($"Unsupported hash algorithm: {hashAlgorithm.Name}", nameof(hashAlgorithm));
    }
}
