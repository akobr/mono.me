using System.Collections.Generic;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The files of a commit, read from the git objects. Usable only as long as the repository is open.
/// </summary>
public sealed class GitCommitSnapshot(Commit commit) : CommitSnapshot(GetFiles(commit.Tree))
{
    public override string? ReadText(string path)
    {
        return (commit[path]?.Target as Blob)?.GetContentText();
    }

    private static IEnumerable<string> GetFiles(Tree tree)
    {
        var trees = new Stack<Tree>([tree]);

        while (trees.TryPop(out var current))
        {
            foreach (var entry in current)
            {
                if (entry.TargetType is TreeEntryTargetType.Tree)
                {
                    trees.Push((Tree)entry.Target);
                    continue;
                }

                // A submodule counts as one file: its commit.
                yield return entry.Path.Replace('\\', '/');
            }
        }
    }
}
