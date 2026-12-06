using System.Linq;
using _42.CLI.Toolkit.Output;

namespace _42.Platform.Cli.Commands.AccessPoints;

// The key of an organization or a project as the delete, restore and purge send it, in their path and as the
// confirmation: trimmed and in lower case, the way the API stores and compares it. It splits at its first dot, as the API
// and -p split it, so a legacy dotted project (a name from before the naming rules) keeps its dots.
internal static class AccessPointKeys
{
    public static bool TryRead(IExtendedConsole console, string? key, string command, out string normalized)
    {
        normalized = key?.Trim().ToLowerInvariant() ?? string.Empty;

        if (normalized.Length == 0)
        {
            console.WriteImportant($"Name the organization or the project: sform account points {command} <organization>[.<project>].");
            return false;
        }

        if (normalized.Split('.', 2).Any(string.IsNullOrWhiteSpace))
        {
            console.WriteImportant($"'{key!.Trim()}' is no access point key; it takes <organization> or <organization>.<project>.");
            return false;
        }

        return true;
    }

    public static bool IsOrganization(string key)
    {
        return !key.Contains('.');
    }
}
