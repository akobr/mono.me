using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// A pattern of paths or branches: <c>*</c> matches anything but a slash, <c>**</c> anything, and <c>?</c> one character that is
/// no slash. Case-sensitive on every system, as git is.
/// </summary>
public sealed class GlobPattern
{
    private readonly Regex _regex;

    private GlobPattern(string text, Regex regex)
    {
        Text = text;
        _regex = regex;
    }

    public string Text { get; }

    public static bool TryParse(string text, [NotNullWhen(true)] out GlobPattern? pattern, [NotNullWhen(false)] out string? error)
    {
        pattern = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "a pattern cannot be empty";
            return false;
        }

        // Other tools know these. Taken literally they would match nothing, without a word.
        if (text.StartsWith('!') || text.AsSpan().IndexOfAny("{}[]") >= 0)
        {
            error = $"'{text}' is not supported; a pattern knows only *, ** and ?";
            return false;
        }

        pattern = new GlobPattern(text, BuildRegex(text));
        return true;
    }

    /// <summary>
    /// Creates a pattern of a text that may contain any character; the ones without a meaning here match themselves.
    /// </summary>
    public static GlobPattern Create(string text)
    {
        return new GlobPattern(text, BuildRegex(text));
    }

    /// <summary>
    /// Creates a pattern of a project file, by the rules of MSBuild: it ignores the case of the letters, and <c>*.*</c> also
    /// matches a file without an extension.
    /// </summary>
    public static GlobPattern CreateForMsBuild(string text)
    {
        const string anyFile = "*.*";
        var isAnyFile = text == anyFile || text.EndsWith($"/{anyFile}", StringComparison.Ordinal);
        return new GlobPattern(text, BuildRegex(isAnyFile ? text[..^2] : text, RegexOptions.IgnoreCase));
    }

    public static bool HasWildcard(string text)
    {
        return text.AsSpan().IndexOfAny('*', '?') >= 0;
    }

    public bool IsMatch(string value)
    {
        return _regex.IsMatch(value);
    }

    public override string ToString()
    {
        return Text;
    }

    private static Regex BuildRegex(string text, RegexOptions options = RegexOptions.None)
    {
        var builder = new StringBuilder(@"\A");

        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '*' when i + 1 < text.Length && text[i + 1] == '*':
                    i++;

                    // '**/' also matches no folder at all: '**/*.md' matches 'readme.md'.
                    if (i + 1 < text.Length && text[i + 1] == '/' && (i < 2 || text[i - 2] == '/'))
                    {
                        i++;
                        builder.Append("(?:.*/)?");
                        break;
                    }

                    builder.Append(".*");
                    break;

                case '*':
                    builder.Append("[^/]*");
                    break;

                case '?':
                    builder.Append("[^/]");
                    break;

                default:
                    builder.Append(Regex.Escape(text[i].ToString()));
                    break;
            }
        }

        // NonBacktracking: the time to match stays linear, whatever pattern a repository has.
        builder.Append(@"\z");
        return new Regex(builder.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking | RegexOptions.Singleline | options);
    }
}
