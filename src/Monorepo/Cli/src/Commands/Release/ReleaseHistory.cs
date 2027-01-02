using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Model;
using LibGit2Sharp;
using Microsoft.Extensions.Options;

namespace _42.Monorepo.Cli.Commands.Release;

/// <summary>
/// Reads from the git history what a new release starts from.
/// </summary>
public sealed class ReleaseHistory(IGitHistoryService historyService, IOptions<ReleaseOptions> configuration)
{
    private readonly ReleaseOptions _options = configuration.Value;

    /// <summary>
    /// Determines whether the current branch is one to release from.
    /// </summary>
    public bool IsOnReleaseBranch(IRepository repository)
    {
        return _options.Branches.Any(pattern => Regex.IsMatch(repository.Head.CanonicalName, pattern, RegexOptions.Singleline));
    }

    /// <summary>
    /// Gets the last release and the changes since then.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="allReleases">All releases of the item, the highest version first.</param>
    /// <param name="folder">The folder of the item in the repository.</param>
    public ReleaseBasis Read(IRepository repository, IReadOnlyList<IRelease> allReleases, string folder)
    {
        var releases = GetReleasesToCountFrom(repository, allReleases);
        var stableReleases = releases.Where(release => !release.Version.IsPrerelease).ToList();

        // Only from the stable releases: a beta can be merged after them, and its changes are not released yet.
        var changesSinceStable = GetChangesSince(stableReleases, folder);

        return new ReleaseBasis
        {
            LastRelease = releases is [var last, ..] ? last : null,
            LastStableRelease = stableReleases.FirstOrDefault(),
            Changes = releases is [{ Version.IsPrerelease: true }, ..]
                ? GetChangesSince(releases, folder)
                : changesSinceStable,
            ChangesSinceStable = changesSinceStable,
        };
    }

    /// <summary>
    /// Determines whether the branch has more changes since its own last release than the ones that count. The others were released
    /// from another branch, such as a fix for an old version that was merged to both.
    /// </summary>
    /// <param name="releasesOfThisBranch">The releases in the history of the current branch.</param>
    /// <param name="folder">The folder of the item in the repository.</param>
    /// <param name="changes">The changes that count.</param>
    public bool HasChangesOfOtherReleases(IEnumerable<IRelease> releasesOfThisBranch, string folder, ReleaseChanges changes)
    {
        var allChanges = GetChangesSince(releasesOfThisBranch, folder);
        return allChanges.Greatest > changes.Greatest || allChanges.Unknown.Count > changes.Unknown.Count;
    }

    /// <summary>
    /// Gets the releases whose commits are in the history of the current branch.
    /// </summary>
    public static IReadOnlyList<IRelease> GetReleasesOfThisBranch(IRepository repository, IReadOnlyList<IRelease> releases)
    {
        var releaseCommits = releases.Select(release => release.CommitId).ToHashSet();

        if (releaseCommits.Count < 1)
        {
            return [];
        }

        // Without ExcludeReachableFrom, which can miss a commit when another one has an older date than its parent.
        var commitsOfThisBranch = repository.Commits
            .QueryBy(new CommitFilter { IncludeReachableFrom = repository.Head.Tip, SortBy = CommitSortStrategies.None })
            .Select(commit => commit.Id)
            .Where(releaseCommits.Contains)
            .Take(releaseCommits.Count)
            .ToHashSet();

        return releases.Where(release => commitsOfThisBranch.Contains(release.CommitId)).ToList();
    }

    /// <summary>
    /// Gets the releases without the prereleases of other branches. The final version of such a prerelease
    /// would be released without its changes. A stable release counts from any branch.
    /// </summary>
    private static IReadOnlyList<IRelease> GetReleasesToCountFrom(IRepository repository, IReadOnlyList<IRelease> releases)
    {
        var prereleases = GetReleasesOfThisBranch(repository, releases.Where(release => release.Version.IsPrerelease).ToList());
        return releases.Where(release => !release.Version.IsPrerelease || prereleases.Contains(release)).ToList();
    }

    private ReleaseChanges GetChangesSince(IEnumerable<IRelease> releases, string folder)
    {
        var report = historyService.GetHistory(folder, releases.Select(release => release.CommitId));
        return new ReleaseChanges(report, _options.Changes);
    }
}
