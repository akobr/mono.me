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
    /// Gets the release commits with the names of their tags. The one that got into the branch as the last one is the first one
    /// here. A release that was reverted later is left out, also when a merge with it was reverted.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="head">The last commit of the branch.</param>
    public static IEnumerable<(Commit Commit, string Tag)> GetReleaseCommits(this IRepository repository, Commit head)
    {
        var reverted = new HashSet<ObjectId>();

        foreach (var commit in GetCommitsByArrival(head))
        {
            // A revert that was reverted itself does not count either.
            if (reverted.Contains(commit.Id))
            {
                continue;
            }

            foreach (Match match in RevertRegex.Matches(commit.Message))
            {
                reverted.UnionWith(GetRevertedCommits(repository, match));
            }

            if (ReleaseCommit.FindTag(commit.MessageShort) is { } tag)
            {
                yield return (commit, tag);
            }
        }
    }

    /// <summary>
    /// Gets the commits by the order in which they got into the branch, the last one first. The dates do not say it: a release can
    /// wait in its pull request while another one is created and merged.
    /// </summary>
    private static Stack<Commit> GetCommitsByArrival(Commit head)
    {
        var commits = new Stack<Commit>();
        var visited = new HashSet<ObjectId>();
        var toProcess = new Stack<(Commit Commit, bool AreParentsDone)>();
        toProcess.Push((head, false));

        while (toProcess.TryPop(out var item))
        {
            if (item.AreParentsDone)
            {
                commits.Push(item.Commit);
                continue;
            }

            if (!visited.Add(item.Commit.Id))
            {
                continue;
            }

            toProcess.Push((item.Commit, true));

            // The first parent is the branch before a merge, so it has to be the first one from the stack.
            foreach (var parent in item.Commit.Parents.Reverse())
            {
                toProcess.Push((parent, false));
            }
        }

        return commits;
    }

    private static IEnumerable<ObjectId> GetRevertedCommits(IRepository repository, Match revert)
    {
        var id = new ObjectId(revert.Groups["id"].Value);

        if (!revert.Groups["parent"].Success
            || repository.Lookup<Commit>(id) is not { } merge
            || repository.Lookup<Commit>(revert.Groups["parent"].Value) is not { } parent)
        {
            return [id];
        }

        // All that the merge has brought in. Without ExcludeReachableFrom, which can miss a commit when the dates are not in order.
        return GetIds(merge).Except(GetIds(parent));

        IEnumerable<ObjectId> GetIds(Commit commit)
        {
            return repository.Commits
                .QueryBy(new CommitFilter { IncludeReachableFrom = commit, SortBy = CommitSortStrategies.None })
                .Select(reachable => reachable.Id);
        }
    }
}
