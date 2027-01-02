using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Triggers.Planning;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// Finds the release commits in a history.
/// </summary>
public static partial class ReleaseCommits
{
    // Git writes it into the message of 'git revert'.
    [GeneratedRegex(@"\bThis reverts commit (?<id>[0-9a-f]{40})\b", RegexOptions.CultureInvariant)]
    private static partial Regex RevertRegex { get; }

    /// <summary>
    /// Gets the release commits with the names of their tags, the newest one first. A release that was reverted later is left out.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="head">The last commit of the history.</param>
    public static IEnumerable<(Commit Commit, string Tag)> GetReleaseCommits(this IRepository repository, Commit head)
    {
        var reverted = new HashSet<string>(StringComparer.Ordinal);

        // A commit always comes before its parents, also when merged branches have older or newer dates.
        var commits = repository.Commits.QueryBy(new CommitFilter
        {
            IncludeReachableFrom = head,
            SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
        });

        foreach (var commit in commits)
        {
            // A revert that was reverted itself does not count either.
            if (reverted.Contains(commit.Sha))
            {
                continue;
            }

            foreach (Match match in RevertRegex.Matches(commit.Message))
            {
                reverted.Add(match.Groups["id"].Value);
            }

            if (ReleaseCommit.FindTag(commit.MessageShort) is { } tag)
            {
                yield return (commit, tag);
            }
        }
    }
}
