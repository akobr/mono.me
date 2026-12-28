using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Storyteller.ConfigurationFormats;

namespace _42.Platform.Cli.GitHubActions;

// The variables sform appends to GITHUB_ENV. Each reaches every later step of the job, third-party actions included,
// and shows in the env block of their logs. The names come from the authors of the configuration, so names that steer
// the runner or the tools of later steps are refused, and so are values the file or the platform cannot carry. No list
// of such names is complete (MSBuild reads every variable), which is why sform asks for a prefix.
internal static class GitHubEnvironmentFile
{
    public const int MaxTotalBytes = 512 * 1024;

    // The names only the runner reads.
    private static readonly string[] RunnerPrefixes = ["GITHUB_", "RUNNER_", "ACTIONS_", "INPUT_", "STATE_"];

    // ENV whatever its value: a file or a command in it runs in the shells of later steps. The names compare without regard to case, prefix included.
    public static bool IsReserved(string name)
    {
        return VariableRules.IsReserved(name)
            || name.Equals(VariableRules.ShellStartupFile, StringComparison.OrdinalIgnoreCase)
            || RunnerPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    // Why nothing may be exported, by names and paths only; empty when the variables can be written.
    public static IReadOnlyList<string> FindRefusals(IReadOnlyList<EnvironmentVariable> variables)
    {
        var refusals = new List<string>();
        var reserved = variables.Where(variable => IsReserved(variable.Name)).ToList();

        if (reserved.Count > 0)
        {
            refusals.Add($"These names would change how the runner or the tools of later steps run, and are never exported: {VariableRules.Describe(reserved)}.");
        }

        refusals.AddRange(VariableRules.FindInvalidValues(variables));
        var total = variables.Sum(variable => (long)Encoding.UTF8.GetByteCount(variable.Name) + 1 + Encoding.UTF8.GetByteCount(variable.Value) + 1);

        if (total > MaxTotalBytes)
        {
            refusals.Add($"The variables take {total.ToString("N0", CultureInfo.InvariantCulture)} bytes as NAME=value lines, more than the {MaxTotalBytes / 1024} KiB sform exports.");
        }

        return refusals;
    }

    // NAME<<DELIMITER, the value and DELIMITER on lines of their own, for each variable: the one syntax that carries any
    // value. One delimiter serves every variable, taken again until no value contains it.
    public static string Build(IReadOnlyList<EnvironmentVariable> variables, Func<string> newDelimiter)
    {
        var delimiter = NewDelimiter(variables, newDelimiter);
        var builder = new StringBuilder();

        foreach (var variable in variables)
        {
            builder.Append(variable.Name).Append("<<").Append(delimiter).Append('\n')
                .Append(variable.Value).Append('\n')
                .Append(delimiter).Append('\n');
        }

        return builder.ToString();
    }

    private static string NewDelimiter(IReadOnlyList<EnvironmentVariable> variables, Func<string> newDelimiter)
    {
        // A random UUID does not repeat; the bound only stops a source that always returns the same delimiter.
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var delimiter = newDelimiter();

            if (delimiter.Length > 0 && !variables.Any(variable => variable.Value.Contains(delimiter, StringComparison.Ordinal)))
            {
                return delimiter;
            }
        }

        throw new InvalidOperationException("No heredoc delimiter that occurs in none of the values.");
    }
}
