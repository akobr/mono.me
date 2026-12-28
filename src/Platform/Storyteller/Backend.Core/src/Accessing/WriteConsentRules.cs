using System.Security.Cryptography;

namespace _42.Platform.Storyteller.Accessing;

// The limits and the code of the write consents (docs/Platform/Storyteller/access.md#write-consents).
public static class WriteConsentRules
{
    public const int DefaultExpiresInHours = 24;

    // 7 days: longer than that, nobody remembers what they allowed.
    public const int MaxExpiresInHours = 168;

    // How long the code of a request can be approved; asking again starts it anew.
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromMinutes(15);

    // Three groups of three digits, 482-915-037. Digits on purpose: a device sign-in shows letters (XXXX-XXXX) and gives
    // full access, so the two must not look alike. A code is looked up among the few requests of one account only, so it
    // need not be unguessable.
    private const int CodeGroupLength = 3;
    private const int CodeLength = 3 * CodeGroupLength;

    public static string NewCode()
    {
        return Format(RandomNumberGenerator.GetString("0123456789", CodeLength));
    }

    // The code as it is stored, from what a person typed: with or without the hyphens and spaces. Null when it can't be a
    // code.
    public static string? NormalizeCode(string? code)
    {
        if (code is null || code.Length > 64)
        {
            return null;
        }

        var digits = string.Concat(code.Where(character => character is not '-' && !char.IsWhiteSpace(character)));
        return digits.Length == CodeLength && digits.All(char.IsAsciiDigit) ? Format(digits) : null;
    }

    private static string Format(string digits)
    {
        return string.Join('-', digits.Chunk(CodeGroupLength).Select(group => new string(group)));
    }
}
