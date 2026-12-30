using System;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// Makes texts from commits, file names and scripts harmless where they are shown: anybody who can open a pull request can choose
/// them.
/// </summary>
internal static class LogText
{
    private const string COMMAND_PREFIX = "::";
    private const string OLD_COMMAND_PREFIX = "##[";

    /// <summary>
    /// Makes one line of a log: without control characters, and without commands of GitHub Actions, which reads
    /// <c>::command::</c> at the start of a line and <c>##[command]</c> anywhere in it.
    /// </summary>
    public static string CreateLine(string text)
    {
        var line = string
            .Concat(text.Select(character => IsUnsafe(character) ? ' ' : character))
            .Replace(OLD_COMMAND_PREFIX, "## [", StringComparison.Ordinal);

        var start = line.Length - line.TrimStart().Length;

        return line.AsSpan(start).StartsWith(COMMAND_PREFIX, StringComparison.Ordinal)
            ? line.Insert(start + 1, " ")
            : line;
    }

    /// <summary>
    /// Makes one line in which everybody sees the characters that nobody sees but that change what is shown: controls, and the ones
    /// for the direction of a text. They become escapes, as in JSON, so two paths that differ only in them stay different.
    /// </summary>
    public static string EscapeControls(string text)
    {
        return text.Any(IsUnsafe) ? string.Concat(text.Select(Escape)) : text;
    }

    /// <summary>
    /// Creates a message that GitHub Actions shows at the run and in the pull request.
    /// </summary>
    /// <param name="level">The level: <c>error</c>, <c>warning</c> or <c>notice</c>.</param>
    /// <param name="text">The text, which may have any characters.</param>
    public static string CreateAnnotation(string level, string text)
    {
        var data = text
            .Replace("%", "%25", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal);

        return $"::{level}::{data}";
    }

    private static string Escape(char character)
    {
        return character switch
        {
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            _ when IsUnsafe(character) => $"\\u{(int)character:X4}",
            _ => character.ToString(),
        };
    }

    // The characters that change the direction of a text are formats and no controls, but hide what a line really says.
    private static bool IsUnsafe(char character)
    {
        return char.IsControl(character)
            || character is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
    }
}
