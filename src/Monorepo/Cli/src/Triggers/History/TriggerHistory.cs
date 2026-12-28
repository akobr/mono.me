using System.Collections.Generic;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// What a range of commits should have started. The same commits always give the same history.
/// </summary>
public sealed record TriggerHistory
{
    /// <summary>
    /// What every output says, because git does not know the results.
    /// </summary>
    public const string NOTICE = "This is what should have started, not what really ran.";

    /// <summary>
    /// Gets the push or pull request that every step is replayed as.
    /// </summary>
    public required PlanContext Context { get; init; }

    /// <summary>
    /// Gets a value indicating whether the whole range is one step.
    /// </summary>
    public bool AsOne { get; init; }

    /// <summary>
    /// Gets the commit before the range; null when it starts with the first commit of the repository.
    /// </summary>
    public string? From { get; init; }

    public required string To { get; init; }

    public required HistoryFilter Filter { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Gets the number of all steps, also of the ones that do not fit the filter.
    /// </summary>
    public int Replayed { get; init; }

    /// <summary>
    /// Gets the number of all steps without a plan.
    /// </summary>
    public int Unplanned { get; init; }

    /// <summary>
    /// Gets the steps that fit the filter, the newest first.
    /// </summary>
    public IReadOnlyList<HistoryStep> Steps { get; init; } = [];
}
