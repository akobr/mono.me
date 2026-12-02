using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// Access tokens of the test issuer, built by hand: a test decides every member of the header and the payload, also
// the ones a library would not let it write.
internal static class TestTokens
{
    public const string Issuer = "https://api.workos.com/user_management/client_test";
    public const string Audience = "client_test";
    public const string SecondAudience = "https://2s.test/app";

    public const string Visitor = "user_01VISITOR";
    public const string OtherVisitor = "user_02OTHER";

    public const string Rs256 = "RS256";

    // A token as AuthKit issues it for a signed-in person, valid for five minutes from 'now'.
    public static string Create(DateTimeOffset now, string subject = Visitor, Action<JsonObject>? change = null, TestKey? key = null, string algorithm = Rs256)
    {
        var payload = Payload(now, subject);
        change?.Invoke(payload);
        return Sign(payload.ToJsonString(), key ?? TestKey.First, algorithm);
    }

    public static JsonObject Payload(DateTimeOffset now, string subject = Visitor)
    {
        return new JsonObject
        {
            ["iss"] = Issuer,
            ["sub"] = subject,
            ["aud"] = Audience,
            ["sid"] = "session_01TEST",
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
        };
    }

    // The payload as it is given, so a test can write what no object holds: a member twice. keyId names another key
    // than the one that signs.
    public static string Sign(string payloadJson, TestKey key, string algorithm = Rs256, string? keyId = null)
    {
        var header = new JsonObject { ["alg"] = algorithm, ["typ"] = "JWT", ["kid"] = keyId ?? key.Id };
        var input = $"{Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(header))}.{Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payloadJson))}";
        var bytes = Encoding.ASCII.GetBytes(input);

        var signature = algorithm switch
        {
            Rs256 => key.Sign(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            "RS384" => key.Sign(bytes, HashAlgorithmName.SHA384, RSASignaturePadding.Pkcs1),
            "PS256" => key.Sign(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss),

            // the classic confusion: the public key of the issuer as the secret of an HMAC
            "HS256" => HMACSHA256.HashData(key.PublicKey, bytes),
            _ => [],
        };

        return $"{input}.{Base64UrlEncoder.Encode(signature)}";
    }
}
