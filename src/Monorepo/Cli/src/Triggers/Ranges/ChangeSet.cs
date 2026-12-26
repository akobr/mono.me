using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// What a range contains, as plain data: nothing of it needs the repository to be open.
/// </summary>
/// <param name="Files">The files that differ between both ends of the range, in ordinal order.</param>
/// <param name="Commits">The commits of the range, the newest first.</param>
public sealed record ChangeSet(IReadOnlyList<string> Files, IReadOnlyList<RangeCommit> Commits)
{
    /// <summary>
    /// Gets the reason why the files are unknown, and every item is affected; null when they are known.
    /// </summary>
    public string? UnknownReason { get; init; }

    /// <summary>
    /// Finds the newest commit that touched a file.
    /// </summary>
    public RangeCommit? FindCommitOf(string file)
    {
        return Commits.FirstOrDefault(commit => commit.HasFile(file));
    }
}
