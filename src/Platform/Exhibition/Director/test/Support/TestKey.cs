using System.Security.Cryptography;
using System.Text.Json.Nodes;

using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// A signing key of the test issuer. Making an RSA key takes a moment, so the tests share two; an RSA object is not
// safe for two threads, so every use of it is one at a time.
internal sealed class TestKey
{
    // The key that the fake's key set publishes from the start.
    public static readonly TestKey First = new("test-key-1");

    // A key that the set does not have until a test adds it: a key that the issuer rotated in.
    public static readonly TestKey Second = new("test-key-2");

    private readonly Lock _gate = new();
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly string _jwk;

    private TestKey(string id)
    {
        Id = id;

        var parameters = _rsa.ExportParameters(includePrivateParameters: false);

        _jwk = new JsonObject
        {
            ["kty"] = "RSA",
            ["use"] = "sig",
            ["alg"] = "RS256",
            ["kid"] = Id,
            ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
            ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
        }.ToJsonString();

        PublicKey = _rsa.ExportSubjectPublicKeyInfo();
    }

    public string Id { get; }

    // The public key as bytes, for the test that uses it as the secret of an HMAC.
    public byte[] PublicKey { get; }

    // The public half, as a key set publishes it.
    public JsonNode ToJwk()
    {
        return JsonNode.Parse(_jwk)!;
    }

    public byte[] Sign(byte[] data, HashAlgorithmName hash, RSASignaturePadding padding)
    {
        lock (_gate)
        {
            return _rsa.SignData(data, hash, padding);
        }
    }
}
