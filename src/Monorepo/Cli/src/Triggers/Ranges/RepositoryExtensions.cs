using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

internal static class RepositoryExtensions
{
    private const string REMOTES_PREFIX = "refs/remotes/";
    private const string REMOTE_PREFIX = $"{REMOTES_PREFIX}origin/";
    private const string LOCAL_PREFIX = "refs/heads/";
    private const string TAGS_PREFIX = "refs/tags/";
    private const string WORKTREES_FOLDER = "/worktrees/";

    private static readonly string[] CommonDefaultBranches = ["main", "master"];

    /// <summary>
    /// Finds the commit of a revision: a hash, a branch or a tag.
    /// </summary>
    public static Commit? FindCommit(this IRepository repository, string? revision)
    {
        // GitHub sends the zeros for a commit that does not exist. A shorter name of zeros can be a branch.
        if (string.IsNullOrWhiteSpace(revision) || revision == ObjectId.Zero.Sha)
        {
            return null;
        }

        try
        {
            return repository.Lookup(revision) switch
            {
                Commit commit => commit,
                TagAnnotation tag => tag.Peel<Commit>(),
                _ => null,
            };
        }
        catch (LibGit2SharpException)
        {
            // An ambiguous or malformed revision, or a tag of something else.
            return null;
        }
    }

    /// <summary>
    /// Finds the default branch. The branch of the remote comes first: the local one can be old, and a CI checkout has none.
    /// </summary>
    public static (string Name, Commit Tip)? FindDefaultBranch(this IRepository repository, string? name = null)
    {
        var names = name is null
            ? CommonDefaultBranches.Prepend(GetRemoteHead(repository)).OfType<string>().ToArray()
            : [name];

        return Find(REMOTE_PREFIX) ?? Find(LOCAL_PREFIX);

        (string Name, Commit Tip)? Find(string prefix)
        {
            foreach (var candidate in names)
            {
                if (repository.FindCommit(prefix + candidate) is { } tip)
                {
                    return (candidate, tip);
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Determines whether the remote is known to have a branch.
    /// </summary>
    public static bool HasRemoteBranch(this IRepository repository, string name)
    {
        return repository.FindCommit(REMOTE_PREFIX + name) is not null;
    }

    /// <summary>
    /// Gets the name of a branch as <see cref="FindDefaultBranch"/> prefers it: the one of the remote when it is known.
    /// </summary>
    public static string GetDisplayName(this IRepository repository, string branch)
    {
        return repository.HasRemoteBranch(branch) ? $"origin/{branch}" : branch;
    }

    /// <summary>
    /// Finds the branch that a revision names, without the name of its remote.
    /// </summary>
    /// <returns>The name; null for any other revision, such as a hash or a tag.</returns>
    public static string? FindBranchName(this IRepository repository, string revision)
    {
        if (FindReference(LOCAL_PREFIX) is { } localBranch)
        {
            return localBranch;
        }

        return FindReference(REMOTES_PREFIX) is { } remoteBranch
            && repository.Network.Remotes.FirstOrDefault(remote => remoteBranch.StartsWith($"{remote.Name}/", StringComparison.Ordinal)) is { } remote
            && remoteBranch != $"{remote.Name}/HEAD"
                ? remoteBranch[(remote.Name.Length + 1)..]
                : null;

        // A branch has several names: 'refs/heads/main', 'heads/main' and 'main'.
        string? FindReference(string prefix)
        {
            // Asking for a name that cannot be one, such as 'main~1', throws.
            return new[] { revision, $"refs/{revision}", prefix + revision }
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && Reference.IsValidName(name) && repository.Refs[name] is not null)
                .Select(name => name[prefix.Length..])
                .FirstOrDefault();
        }
    }

    /// <summary>
    /// Finds the longer name of a branch that has the same name as a tag, because git takes the tag.
    /// </summary>
    /// <returns>The name, such as <c>heads/v1</c>; null when the revision is not both.</returns>
    public static string? FindBranchBehindTag(this IRepository repository, string revision)
    {
        if (!Reference.IsValidName(TAGS_PREFIX + revision) || repository.Refs[TAGS_PREFIX + revision] is null)
        {
            return null;
        }

        return new[] { LOCAL_PREFIX, REMOTES_PREFIX }
            .Where(prefix => repository.Refs[prefix + revision] is not null)
            .Select(prefix => (prefix + revision)["refs/".Length..])
            .FirstOrDefault();
    }

    public static bool IsAncestor(this IRepository repository, Commit ancestor, Commit commit)
    {
        return repository.ObjectDatabase.FindMergeBase(ancestor, commit)?.Id == ancestor.Id;
    }

    /// <summary>
    /// Finds where a commit left a branch, and creates the range from there.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="target">The branch.</param>
    /// <param name="head">The commit.</param>
    /// <param name="notes">Gets what the plan should say about the range.</param>
    /// <returns>The range; null when they have no commit in common.</returns>
    public static CommitRange? FindRange(this IRepository repository, (string Name, Commit Tip) target, Commit head, ICollection<string> notes)
    {
        if (repository.ObjectDatabase.FindMergeBase(target.Tip, head) is not { } mergeBase)
        {
            return null;
        }

        // With one merge base, both have the same commits. With more, the target has some that the one found here has not.
        if (CountCommits(mergeBase) > CountCommits(target.Tip))
        {
            notes.Add($"The branch and '{target.Name}' were merged into each other, so there is more than one commit to compare with. The changed files can differ from the ones of a pull request.");
        }

        return new CommitRange(mergeBase.Sha, head.Sha) { KnownCommit = target.Tip.Sha };

        int CountCommits(Commit excluded)
        {
            return repository.Commits.QueryBy(new CommitFilter { IncludeReachableFrom = head, ExcludeReachableFrom = excluded }).Count();
        }
    }

    /// <exception cref="TriggerException">The clone is shallow.</exception>
    public static void EnsureFullHistory(this IRepository repository)
    {
        if (repository.IsShallow())
        {
            throw new TriggerException("The clone has only a part of the history, so the range of commits cannot be read. Fetch all of it: 'fetch-depth: 0' of actions/checkout, or 'git fetch --unshallow'.");
        }
    }

    /// <summary>
    /// Determines whether the clone has only a part of the history.
    /// </summary>
    public static bool IsShallow(this IRepository repository)
    {
        return repository.Info.IsShallow || IsWorktreeOfShallowClone(repository);
    }

    // Git writes only into the folder of the clone that it is shallow. The one of a linked worktree is '.git/worktrees/<name>'. What is
    // deeper is no worktree, but a submodule in one, with a history of its own.
    private static bool IsWorktreeOfShallowClone(IRepository repository)
    {
        var path = repository.Info.Path.Replace('\\', '/');
        var index = path.LastIndexOf(WORKTREES_FOLDER, StringComparison.Ordinal);

        if (index < 0 || path[(index + WORKTREES_FOLDER.Length)..].Trim('/').Contains('/') || !Repository.IsValid(path[..index]))
        {
            return false;
        }

        using var clone = new Repository(path[..index]);
        return clone.Info.IsShallow;
    }

    private static string? GetRemoteHead(IRepository repository)
    {
        return repository.Refs[REMOTE_PREFIX + "HEAD"] is SymbolicReference head
            && head.TargetIdentifier.StartsWith(REMOTE_PREFIX, StringComparison.Ordinal)
                ? head.TargetIdentifier[REMOTE_PREFIX.Length..]
                : null;
    }
}
