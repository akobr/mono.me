using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Testing.UI.Automation.Runtime.Browsers;

// Replaces secrets by *** in text that is logged or thrown, in every form a URL or a JSON document may carry them:
// as is, URL-encoded (%20 and + for a space), JSON-escaped and both together, and as Playwright quotes it (a value in an
// ARIA snapshot or in the call log: \" and \\, where JSON of .NET has \u0022, and in a quoted key of the snapshot's YAML
// each ' twice), each also trimmed (a value pasted with a trailing newline still authenticates, because the capabilities
// send it trimmed) and with one space for each run of white space, as a page shows it. Playwright 1.63 and 1.64 leave the
// query out of the endpoint in their call log, but an error of the grid, or of another Playwright version, may still
// echo the caps URL; and Playwright's call log of fill and type keeps the typed value, e.g. a password. A secret shorter
// than MinimumLength is left alone, as replacing it would mask ordinary text everywhere (the settings warn about it).
internal sealed class SecretRedactor
{
    public const int MinimumLength = 4;

    // The shortest part of a secret that RedactParts replaces, and the length of the blocks it is found by: a part of
    // that length always holds a whole block that starts at a multiple of the block's length.
    public const int MinimumPartLength = 12;
    private const int BlockLength = 6;

    private readonly string[] forms;

    public SecretRedactor(params string?[] secrets)
        : this((IEnumerable<string?>)secrets)
    {
    }

    public SecretRedactor(IEnumerable<string?> secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);

        forms = secrets
            .Where(secret => !string.IsNullOrEmpty(secret))
            .SelectMany(secret => new[] { secret!, secret!.Trim(), string.Join(' ', secret!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) })
            .Where(secret => secret.Trim().Length >= MinimumLength)
            .SelectMany(Forms)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(form => form.Length)
            .ToArray();
    }

    // Finds a secret in any of its forms in the text of an element, by a locator of Playwright; null without a secret. One
    // expression, as each locator reads the whole page. It runs in the browser: \uXXXX for every other character than a
    // letter or a digit means the same in .NET and in JavaScript, and needs no escaping in a selector. White space is any,
    // as the source of a page can break a line where the page shows a space.
    public Regex? TextPattern => forms.Length == 0
        ? null
        : new Regex(string.Join('|', forms.Select(InPattern).Distinct(StringComparer.Ordinal)), RegexOptions.IgnoreCase);

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text) || forms.Length == 0)
        {
            return text ?? string.Empty;
        }

        foreach (var form in forms)
        {
            text = text.Replace(form, SettingsRedaction.Mask, StringComparison.Ordinal);
        }

        return text;
    }

    // As Redact, and then every part of a secret of at least MinimumPartLength characters: the message of a failed
    // assertion may show only a window around the first difference of two texts (about 50 characters with TUnit), so a
    // secret in one of them is cut. For the text of a failure only; a part of a secret can be ordinary text elsewhere.
    public string RedactParts(string? text)
    {
        var redacted = Redact(text);
        var parts = forms.SelectMany(form => PartsIn(redacted, form)).OrderBy(part => part.Start).ToArray();
        if (parts.Length == 0)
        {
            return redacted;
        }

        // Two forms of a secret can match different lengths of the same place: what overlaps is one part.
        var result = new StringBuilder(redacted.Length);
        var done = 0;
        foreach (var (start, end) in parts)
        {
            if (start >= done)
            {
                result.Append(redacted, done, start - done).Append(SettingsRedaction.Mask);
            }

            done = Math.Max(done, end);
        }

        return result.Append(redacted, done, redacted.Length - done).ToString();
    }

    // Where the text has at least MinimumPartLength characters in a row that the form has too.
    private static IEnumerable<(int Start, int End)> PartsIn(string text, string form)
    {
        for (var block = 0; form.Length >= MinimumPartLength && block + BlockLength <= form.Length; block += BlockLength)
        {
            for (var at = text.IndexOf(form.Substring(block, BlockLength), StringComparison.Ordinal);
                at >= 0;
                at = text.IndexOf(form.Substring(block, BlockLength), at + 1, StringComparison.Ordinal))
            {
                var before = 0;
                while (at > before && block > before && text[at - before - 1] == form[block - before - 1])
                {
                    before++;
                }

                var after = BlockLength;
                while (at + after < text.Length && block + after < form.Length && text[at + after] == form[block + after])
                {
                    after++;
                }

                if (before + after >= MinimumPartLength)
                {
                    yield return (at - before, at + after);
                }
            }
        }
    }

    private static string InPattern(string form)
    {
        var words = Regex.Split(form, @"\s+").Select(word => string.Concat(word.Select(character => char.IsAsciiLetterOrDigit(character) ? character.ToString() : $"\\u{(int)character:X4}")));
        return string.Join(@"\s+", words);
    }

    private static IEnumerable<string> Forms(string secret)
    {
        var json = JsonEncodedText.Encode(secret).ToString();
        var quoted = secret
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
        foreach (var value in new[] { secret, json, quoted, quoted.Replace("'", "''", StringComparison.Ordinal) })
        {
            yield return value;
            yield return Uri.EscapeDataString(value);
            yield return WebUtility.UrlEncode(value);
        }
    }
}
