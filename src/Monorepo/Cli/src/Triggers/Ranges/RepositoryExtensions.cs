using System;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

internal static class RepositoryExtensions
{
    private const string REMOTE_PREFIX = "refs/remotes/origin/";
    private const string LOCAL_PREFIX = "refs/heads/";

    private static readonly string[] CommonDefaultBranches = ["main", "master"];

    /// <summary>
    /// Finds the commit of a revision: a hash, a branch or a tag.
    /// </summary>
    public static Commit? FindCommit(this IRepository repository, string? revision)
    {
        if (string.IsNullOrWhiteSpace(revision) || revision.All(character => character == '0'))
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

    public static bool IsAncestor(this IRepository repository, Commit ancestor, Commit commit)
    {
        return repository.ObjectDatabase.FindMergeBase(ancestor, commit)?.Id == ancestor.Id;
    }

    /// <exception cref="TriggerException">The clone is shallow.</exception>
    public static void EnsureFullHistory(this IRepository repository)
    {
        if (repository.Info.IsShallow)
        {
            throw new TriggerException("The clone has only a part of the history, so the range of commits cannot be read. Fetch all of it: 'fetch-depth: 0' of actions/checkout, or 'git fetch --unshallow'.");
        }
    }

    private static string? GetRemoteHead(IRepository repository)
    {
        return repository.Refs[REMOTE_PREFIX + "HEAD"] is SymbolicReference head
            && head.TargetIdentifier.StartsWith(REMOTE_PREFIX, StringComparison.Ordinal)
                ? head.TargetIdentifier[REMOTE_PREFIX.Length..]
                : null;
    }
}
