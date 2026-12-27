using Semver;

namespace _42.Monorepo.Cli.Versioning;

public interface IVersionTemplate
{
    string Template { get; }

    SemVersion Version { get; }

    /// <summary>
    /// Gets a value indicating whether the template holds the patch number. Without it, git counts the number.
    /// </summary>
    bool HasPatch { get; }
}
