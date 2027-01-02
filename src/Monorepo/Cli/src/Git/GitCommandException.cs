using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// A call of git or gh has failed. The message is its own text, without its hints and without credentials.
/// </summary>
public sealed class GitCommandException(string command, string error)
    : Exception(CreateMessage(command, GitCommandLine.HideCredentials(error)))
{
    private const int MAX_FIRST_LINES = 4;

    // A hook writes its reason at the end, and then comes the one of git.
    private const int MAX_LAST_LINES = 12;

    /// <summary>
    /// Gets a value indicating whether a push can have got through: it has failed, and after it the remote cannot be read.
    /// </summary>
    public bool IsPushUncertain { get; init; }

    private static string CreateMessage(string command, string error)
    {
        var lines = error
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("hint:", StringComparison.Ordinal))
            .ToList();

        return lines.Count > 0
            ? string.Join('\n', Shorten(lines))
            : $"'{command}' has failed without a message.";
    }

    private static IEnumerable<string> Shorten(List<string> lines)
    {
        var skippedCount = lines.Count - MAX_FIRST_LINES - MAX_LAST_LINES;

        return skippedCount > 1
            ? [.. lines.Take(MAX_FIRST_LINES), $"... {skippedCount} more lines ...", .. lines.TakeLast(MAX_LAST_LINES)]
            : lines;
    }
}
