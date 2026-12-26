using System.Globalization;
using System.Text;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// Escapes texts for Markdown of GitHub, also inside of tables.
/// </summary>
internal static class MarkdownText
{
    private const string PLAIN_PUNCTUATION = " /,;-()'";

    /// <summary>
    /// Writes everything but letters, digits and harmless punctuation as an HTML entity. An entity is shown as its character and
    /// not read as Markdown or HTML, so there is no list of dangerous characters that could miss one. A dot is not harmless:
    /// GitHub makes a link of every 'www.example.com'.
    /// </summary>
    public static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (var rune in LogText.CreateLine(text).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || (rune.IsAscii && PLAIN_PUNCTUATION.Contains((char)rune.Value)))
            {
                builder.Append(rune);
                continue;
            }

            builder.Append(CultureInfo.InvariantCulture, $"&#{rune.Value};");
        }

        return builder.ToString();
    }
}
