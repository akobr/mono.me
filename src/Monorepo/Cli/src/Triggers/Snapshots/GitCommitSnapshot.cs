using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The files of a commit, read from the git objects. Usable only as long as the repository is open.
/// </summary>
public sealed class GitCommitSnapshot : CommitSnapshot
{
    private readonly ObjectId _root;
    private readonly GitObjectCache _cache;

    /// <param name="commit">The commit.</param>
    /// <param name="cache">What is already known from other commits of the same repository.</param>
    public GitCommitSnapshot(Commit commit, GitObjectCache cache)
        : base(GetFiles(commit.Tree.Id, cache))
    {
        _root = commit.Tree.Id;
        _cache = cache;
    }

    public override T? Read<T>(string path, Func<string, T> parse)
        where T : class
    {
        return FindBlob(path) is { } blob ? _cache.Read(blob, parse) : null;
    }

    private static IEnumerable<string> GetFiles(ObjectId root, GitObjectCache cache)
    {
        var folders = new Stack<(string Prefix, ObjectId Tree)>([(string.Empty, root)]);

        while (folders.TryPop(out var folder))
        {
            foreach (var entry in cache.GetEntries(folder.Tree))
            {
                if (entry.Type is TreeEntryTargetType.Tree)
                {
                    folders.Push(($"{folder.Prefix}{entry.Name}/", entry.Id));
                    continue;
                }

                // A submodule counts as one file: its commit.
                yield return $"{folder.Prefix}{entry.Name}".Replace('\\', '/');
            }
        }
    }

    private ObjectId? FindBlob(string path)
    {
        var names = path.Split('/');
        var tree = _root;

        foreach (var name in names.SkipLast(1))
        {
            if (Find(tree, name) is not { Type: TreeEntryTargetType.Tree } folder)
            {
                return null;
            }

            tree = folder.Id;
        }

        return Find(tree, names[^1]) is { Type: TreeEntryTargetType.Blob } file ? file.Id : null;
    }

    private GitEntry? Find(ObjectId tree, string name)
    {
        return _cache.GetEntries(tree).FirstOrDefault(entry => entry.Name == name);
    }
}
