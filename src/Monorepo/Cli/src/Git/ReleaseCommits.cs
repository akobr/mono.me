using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Triggers.Planning;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// Finds the release commits in a history.
/// </summary>
public static partial class ReleaseCommits
{
    // Git writes it into the message of 'git revert'. For a merge it adds the parent whose state is back.
    [GeneratedRegex(@"\bThis reverts commit (?<id>[0-9a-f]{40})\b(,\s+reversing\s+changes\s+made\s+to\s+(?<parent>[0-9a-f]{40})\b)?", RegexOptions.CultureInvariant)]
    private static partial Regex RevertRegex { get; }

    /// <summary>
    /// Gets the release commits of a branch with the names of their tags. The one that got into the branch as the last one is the
    /// first one here. A release that was reverted later is left out, also when a merge with it was reverted.
    /// </summary>
    /// <param name="head">The last commit of the branch.</param>
    public static IEnumerable<(Commit Commit, string Tag)> GetReleaseCommits(this Commit head)
    {
        var history = new BranchHistory(head);
        var reverted = new HashSet<int>();

        for (var index = history.Count - 1; index >= 0; index--)
        {
            // A revert that was reverted itself does not count either.
            if (reverted.Contains(index))
            {
                continue;
            }

            var commit = history[index];

            foreach (Match match in RevertRegex.Matches(commit.Message))
            {
                reverted.UnionWith(GetRevertedCommits(history, match));
            }

            if (ReleaseCommit.FindTag(commit.MessageShort) is { } tag && !HasMergedRelease(index, tag))
            {
                yield return (commit, tag);
            }
        }

        // GitHub can give the title of the pull request to the merge commit. The release is then the commit that it has brought in,
        // and not the merge, which can have other changes too. This is so also when that commit was reverted later.
        bool HasMergedRelease(int index, string tag)
        {
            return history.IsMerge(index)
                && history.GetCommitsOfMerge(index).Any(merged => merged != index
                    && ReleaseCommit.FindTag(history[merged].MessageShort) == tag);
        }
    }

    private static IEnumerable<int> GetRevertedCommits(BranchHistory history, Match revert)
    {
        // A commit that is not in the branch does not matter.
        if (history.Find(revert.Groups["id"].Value) is not { } index)
        {
            return [];
        }

        return revert.Groups["parent"].Success && history.Find(revert.Groups["parent"].Value) is { } parent
            ? history.GetCommitsOfMerge(index, parent)
            : [index];
    }
}
