using System;
using System.Diagnostics.CodeAnalysis;
using Semver;

namespace _42.Monorepo.Cli.Versioning;

/// <summary>
/// The only place that reads a version from a text, so every command accepts the same versions.
/// </summary>
public static class VersionText
{
    // The patch number is optional, as in version.json: '1.0', '0.1-alpha', '1.0-beta.1'. Without a style Semver needs all three parts.
    private const SemVersionStyles STYLE = SemVersionStyles.OptionalPatch;

    public static SemVersion Parse(string text)
    {
        return TryParse(text, out var version)
            ? version
            : throw new FormatException($"'{text}' is not a version.");
    }

    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out SemVersion? version)
    {
        if (SemVersion.TryParse(text, STYLE, out version)
            && version.Major <= int.MaxValue
            && version.Minor <= int.MaxValue
            && version.Patch <= int.MaxValue)
        {
            return true;
        }

        // Semver has no limit for the numbers, but the version library reads them as int and crashes for a greater one.
        version = null;
        return false;
    }

    /// <summary>
    /// Creates the message for a text that is no version.
    /// </summary>
    public static string GetInvalidMessage(string? text)
    {
        return $"'{text}' is not a version. Use a format such as 1.0, 1.0.0 or 1.0-beta.1.";
    }
}
