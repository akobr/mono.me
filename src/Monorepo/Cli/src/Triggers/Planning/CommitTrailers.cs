using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// The requests in the message of a commit: <c>Mrepo-Trigger: &lt;event&gt; &lt;item path&gt;</c>.
/// </summary>
/// <param name="Requests">The values of the trailers.</param>
/// <param name="MisplacedLines">Lines that look like a trailer, but are not at the end of the message.</param>
internal sealed partial record CommitTrailers(IReadOnlyList<string> Requests, IReadOnlyList<string> MisplacedLines)
{
    public const string KEY = "Mrepo-Trigger";

    [GeneratedRegex(@"\A(?<key>[A-Za-z0-9][A-Za-z0-9-]*):[ \t]*(?<value>.*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex TrailerRegex { get; }

    /// <summary>
    /// Reads the trailers at the end of a message: all last paragraphs that have only trailers. Git takes just the very last
    /// paragraph, and would miss a request above a separate paragraph with a co-author.
    /// </summary>
    public static CommitTrailers Parse(string message)
    {
        var lines = message.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        var start = FindStart(lines);

        return new CommitTrailers(
            GetValues(lines[start..]).ToList(),
            GetValues(lines[..start]).ToList());

        static IEnumerable<string> GetValues(IEnumerable<string> lines)
        {
            return lines
                .Select(line => TrailerRegex.Match(line))
                .Where(match => match.Success && match.Groups["key"].Value.Equals(KEY, StringComparison.OrdinalIgnoreCase))
                .Select(match => match.Groups["value"].Value.Trim());
        }
    }

    private static int FindStart(string[] lines)
    {
        var start = lines.Length;

        // The first line is the subject and never a trailer, also when it is the only line and looks like one.
        for (var i = lines.Length - 1; i > 0; i--)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                if (!IsContinuation(lines[i]) && !TrailerRegex.IsMatch(lines[i]))
                {
                    break;
                }

                continue;
            }

            if (IsContinuation(lines[i + 1]))
            {
                // An indented paragraph continues nothing; it is a quote or code.
                break;
            }

            // Everything below this line is made of trailers.
            start = i + 1;
        }

        return start;

        static bool IsContinuation(string line)
        {
            return !string.IsNullOrWhiteSpace(line) && line[0] is ' ' or '\t';
        }
    }
}
