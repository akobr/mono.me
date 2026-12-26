using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// A pattern of paths or branches: <c>*</c> matches anything but a slash, <c>**</c> anything, and <c>?</c> one character that is
/// no slash. Case-sensitive on every system, as git is.
/// </summary>
/// <remarks>
/// No regular expression: a repository can have thousands of patterns, and one with <c>RegexOptions.NonBacktracking</c>, which
/// a crafted pattern cannot slow down, takes up to 1.2 MB of memory.
/// </remarks>
public sealed class GlobPattern
{
    private const int MAXIMUM_ON_STACK = 256;

    private readonly Token[] _tokens;
    private readonly bool _ignoresCase;

    private GlobPattern(string text, Token[] tokens, bool ignoresCase = false)
    {
        Text = text;
        _tokens = tokens;
        _ignoresCase = ignoresCase;
    }

    private enum TokenKind
    {
        /// <summary>The character itself.</summary>
        Character,

        /// <summary>One character that is no slash.</summary>
        OneInFolder,

        /// <summary>Any characters that are no slashes, also none.</summary>
        AnyInFolder,

        /// <summary>Any characters, also none.</summary>
        Anything,

        /// <summary>Reads nothing: the <see cref="Folders"/> after it can be left out.</summary>
        NoFolder,

        /// <summary>Any characters up to a slash.</summary>
        Folders,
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

        pattern = new GlobPattern(text, Parse(text));
        return true;
    }

    /// <summary>
    /// Creates a pattern of a text that may contain any character; the ones without a meaning here match themselves.
    /// </summary>
    public static GlobPattern Create(string text)
    {
        return new GlobPattern(text, Parse(text));
    }

    /// <summary>
    /// Creates a pattern of a project file, by the rules of MSBuild: it ignores the case of the letters, and <c>*.*</c> also
    /// matches a file without an extension.
    /// </summary>
    public static GlobPattern CreateForMsBuild(string text)
    {
        const string anyFile = "*.*";
        var isAnyFile = text == anyFile || text.EndsWith($"/{anyFile}", StringComparison.Ordinal);
        return new GlobPattern(text, Parse((isAnyFile ? text[..^2] : text).ToUpperInvariant()), ignoresCase: true);
    }

    public static bool HasWildcard(string text)
    {
        return text.AsSpan().IndexOfAny('*', '?') >= 0;
    }

    public bool IsMatch(string value)
    {
        // A place is true when the text up to here can end before the token with the same index; the last one is the whole pattern.
        var count = _tokens.Length + 1;
        var places = count <= MAXIMUM_ON_STACK ? stackalloc bool[count] : new bool[count];
        places[0] = true;
        SkipOptionalTokens(_tokens, places);

        foreach (var item in value)
        {
            var character = _ignoresCase ? char.ToUpperInvariant(item) : item;
            var isAnyLeft = false;

            // From the end, because a place depends on the one before it as it was before this character.
            for (var i = _tokens.Length; i >= 0; i--)
            {
                places[i] = (places[i] && i < _tokens.Length && _tokens[i].Repeats(character))
                    || (i > 0 && places[i - 1] && _tokens[i - 1].Ends(character));
                isAnyLeft |= places[i];
            }

            if (!isAnyLeft)
            {
                return false;
            }

            SkipOptionalTokens(_tokens, places);
        }

        return places[^1];
    }

    public override string ToString()
    {
        return Text;
    }

    // All places are followed at once, instead of one after another with a way back. So the time is never more than the length of
    // the text times the length of the pattern, whatever pattern a repository has.
    private static void SkipOptionalTokens(ReadOnlySpan<Token> tokens, Span<bool> places)
    {
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!places[i])
            {
                continue;
            }

            switch (tokens[i].Kind)
            {
                case TokenKind.AnyInFolder:
                case TokenKind.Anything:
                    places[i + 1] = true;
                    break;

                case TokenKind.NoFolder:
                    places[i + 1] = true;
                    places[i + 2] = true;
                    break;
            }
        }
    }

    private static Token[] Parse(string text)
    {
        var tokens = new List<Token>(text.Length);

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
                        tokens.Add(new Token(TokenKind.NoFolder));
                        tokens.Add(new Token(TokenKind.Folders));
                        break;
                    }

                    tokens.Add(new Token(TokenKind.Anything));
                    break;

                case '*':
                    tokens.Add(new Token(TokenKind.AnyInFolder));
                    break;

                case '?':
                    tokens.Add(new Token(TokenKind.OneInFolder));
                    break;

                default:
                    tokens.Add(new Token(TokenKind.Character, text[i]));
                    break;
            }
        }

        return [.. tokens];
    }

    private readonly record struct Token(TokenKind Kind, char Character = default)
    {
        /// <summary>Whether the place in the pattern stays the same after a character of the text.</summary>
        public bool Repeats(char character)
        {
            return Kind is TokenKind.Anything or TokenKind.Folders || (Kind is TokenKind.AnyInFolder && character != '/');
        }

        /// <summary>Whether a character of the text ends this token.</summary>
        public bool Ends(char character)
        {
            return Kind switch
            {
                TokenKind.Character => character == Character,
                TokenKind.OneInFolder => character != '/',
                TokenKind.Folders => character == '/',
                _ => false,
            };
        }
    }
}
