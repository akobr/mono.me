using System;
using System.Linq;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// A call of git or gh has failed. The message is its own text, without its hints and without credentials.
/// </summary>
public sealed class GitCommandException(string command, string error)
    : Exception(CreateMessage(command, GitCommandLine.HideCredentials(error)))
{
    private const int MAX_LINES = 12;

    private static string CreateMessage(string command, string error)
    {
        var lines = error
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("hint:", StringComparison.Ordinal))
            .Take(MAX_LINES)
            .ToList();

        return lines.Count > 0
            ? string.Join('\n', lines)
            : $"'{command}' has failed without a message.";
    }
}
