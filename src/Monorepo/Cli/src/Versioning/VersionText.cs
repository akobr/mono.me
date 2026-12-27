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
        return SemVersion.Parse(text, STYLE);
    }

    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out SemVersion? version)
    {
        return SemVersion.TryParse(text, STYLE, out version);
    }
}
