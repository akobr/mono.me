using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// What to run for a range of commits, and why. The same commits always give the same plan.
/// </summary>
public sealed record TriggerPlan
{
    public const int CURRENT_SCHEMA = 1;

    public int Schema { get; init; } = CURRENT_SCHEMA;

    public required PlanContext Context { get; init; }

    /// <summary>
    /// Gets the commit the files are compared with; null when it is unknown.
    /// </summary>
    public string? Base { get; init; }

    public required string Head { get; init; }

    /// <summary>
    /// Gets the reason why the base is unknown, and every item is affected.
    /// </summary>
    public string? UnknownRange { get; init; }

    public IReadOnlyList<PlanCommit> Commits { get; init; } = [];

    public IReadOnlyList<string> ChangedFiles { get; init; } = [];

    /// <summary>
    /// Gets the changed files that affect nothing by the configuration.
    /// </summary>
    public IReadOnlyList<string> IgnoredFiles { get; init; } = [];

    public IReadOnlyList<AffectedItem> Items { get; init; } = [];

    /// <summary>
    /// Gets the events to run by their stage, <c>1</c> to <c>3</c>.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PlannedEvent>> Stages { get; init; } = new Dictionary<string, IReadOnlyList<PlannedEvent>>();

    /// <summary>
    /// Gets the declared events that do not run.
    /// </summary>
    public IReadOnlyList<SkippedEvent> Skipped { get; init; } = [];

    /// <summary>
    /// Gets what somebody asked for and does not get, such as a trailer with an unknown item.
    /// </summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Finds the subject of a commit of the plan.
    /// </summary>
    public string? FindSubject(string commit)
    {
        return Commits.FirstOrDefault(planned => planned.Id == commit)?.Subject;
    }

    public PlannedEvent? FindEvent(string eventName, string item)
    {
        return Stages.Values
            .SelectMany(events => events)
            .FirstOrDefault(planned => planned.Event == eventName && planned.Item == item);
    }
}
