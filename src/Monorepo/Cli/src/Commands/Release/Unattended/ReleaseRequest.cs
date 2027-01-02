using _42.Monorepo.Cli.Versioning;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The answers for a release without questions.
/// </summary>
/// <param name="Version">The version to release, or null to calculate it.</param>
/// <param name="Publishing">What happens with the release commit.</param>
/// <param name="Remote">The name of the remote.</param>
/// <param name="IsDryRun">Only check and show the release.</param>
public sealed record ReleaseRequest(VersionTemplate? Version, ReleasePublishing Publishing, string Remote, bool IsDryRun);
