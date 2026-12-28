using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// One replayed push or pull request, as plain data: nothing of it needs the repository to be open.
/// </summary>
/// <param name="Base">The commit it is compared with; null when there is none.</param>
/// <param name="Head">The commit it ends with.</param>
public sealed record HistoryStep(string? Base, string Head)
{
    /// <summary>
    /// Gets the commits of the step, the newest first: mostly one, and with a merge commit also the ones that it brought in.
    /// </summary>
    public required IReadOnlyList<HistoryCommit> Commits { get; init; }

    /// <summary>
    /// Gets the files that differ from the base; without a base all files.
    /// </summary>
    public required IReadOnlyList<string> ChangedFiles { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Gets the plan; null when there is none because of the <see cref="Errors"/>.
    /// </summary>
    public TriggerPlan? Plan { get; init; }

    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>
    /// Gets the events of the plan that start, in the order of their stages.
    /// </summary>
    public IReadOnlyList<StartedEvent> Started { get; init; } = [];

    /// <summary>
    /// Gets the paths of all items that the repository had, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> AllItems { get; init; } = [];

    /// <summary>
    /// Gets the commit that the step ends with.
    /// </summary>
    public HistoryCommit HeadCommit => Commits.First(commit => commit.Id == Head);
}
