using _42.Monorepo.Cli.Model;

namespace _42.Monorepo.Cli.Commands.Release;

/// <summary>
/// What a new release starts from: the last one, and the changes since then.
/// </summary>
public sealed class ReleaseBasis
{
    public required IRelease? LastRelease { get; init; }

    public required IRelease? LastStableRelease { get; init; }

    /// <summary>
    /// Gets the changes since the last release.
    /// </summary>
    public required ReleaseChanges Changes { get; init; }

    /// <summary>
    /// Gets the changes since the last stable release. They are the same ones, unless the last release is a prerelease.
    /// </summary>
    public required ReleaseChanges ChangesSinceStable { get; init; }

    public bool IsAfterPrerelease => LastRelease is { Version.IsPrerelease: true };
}
