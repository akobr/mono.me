using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// All commits of a branch in the order in which they got into it. The dates do not say it: a release can wait in its pull
/// request while another one is created and merged.
/// </summary>
internal sealed class BranchHistory
{
    private readonly List<Commit> _commits = [];
    private readonly List<int[]> _parents = [];
    private readonly Dictionary<ObjectId, int> _indexes = [];

    /// <param name="head">The last commit of the branch.</param>
    public BranchHistory(Commit head)
    {
        var visited = new HashSet<ObjectId>();
        var toProcess = new Stack<(Commit Commit, bool AreParentsDone)>();
        toProcess.Push((head, false));

        while (toProcess.TryPop(out var item))
        {
            if (item.AreParentsDone)
            {
                Add(item.Commit);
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
    }

    public int Count => _commits.Count;

    public Commit this[int index] => _commits[index];

    public int? Find(string id)
    {
        return _indexes.TryGetValue(new ObjectId(id), out var index) ? index : null;
    }

    public bool IsMerge(int index) => _parents[index].Length > 1;

    /// <summary>
    /// Gets what a merge has brought in, and the merge itself.
    /// </summary>
    /// <param name="merge">The merge.</param>
    /// <param name="parent">The commit that was there before it, by default its first parent.</param>
    public IEnumerable<int> GetCommitsOfMerge(int merge, int? parent = null)
    {
        var (after, before) = (GetReachable(merge), GetReachable(parent ?? _parents[merge][0]));
        return Enumerable.Range(0, merge + 1).Where(index => after[index] && !before[index]);
    }

    private void Add(Commit commit)
    {
        // The parents are already here, so they have lower indexes.
        _parents.Add(commit.Parents.Select(parent => _indexes[parent.Id]).ToArray());
        _indexes.Add(commit.Id, _commits.Count);
        _commits.Add(commit);
    }

    private bool[] GetReachable(int start)
    {
        var isReachable = new bool[Count];
        isReachable[start] = true;

        for (var index = start; index >= 0; index--)
        {
            if (isReachable[index])
            {
                foreach (var parent in _parents[index])
                {
                    isReachable[parent] = true;
                }
            }
        }

        return isReachable;
    }
}
