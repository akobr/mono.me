using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace _42.Platform.Storyteller.ChangeEvents;

// The signing secrets of webhooks in the form of Standard Webhooks: whsec_ and the base64 of 32 random bytes, which are
// the key of the HMAC-SHA256 signatures.
public static class WebhookSecrets
{
    public const string Prefix = "whsec_";
    public const int KeySize = 32;

    public static string Generate()
    {
        var key = RandomNumberGenerator.GetBytes(KeySize);

        try
        {
            return Prefix + Convert.ToBase64String(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // The HMAC key of a secret: the bytes after whsec_. False for anything else.
    public static bool TryGetKey(string? secret, [NotNullWhen(true)] out byte[]? key)
    {
        key = null;

        if (secret is null || !secret.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var buffer = new byte[KeySize];

        if (!Convert.TryFromBase64Chars(secret.AsSpan(Prefix.Length), buffer, out var written) || written != KeySize)
        {
            return false;
        }

        key = buffer;
        return true;
    }
}
