using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// An event that runs for the item that declares it.
/// </summary>
public sealed record PlannedEvent(string Event, string Item)
{
    public required string Script { get; init; }

    public required string Runner { get; init; }

    /// <summary>
    /// Gets the environment of the job; empty for none, as a workflow expects it.
    /// </summary>
    public string Environment { get; init; } = string.Empty;

    public IReadOnlyList<string> Requires { get; init; } = [];

    public IReadOnlyList<string> Secrets { get; init; } = [];

    /// <summary>
    /// Gets the affected items that the event covers. The declaring item itself among them means all of it.
    /// </summary>
    public IReadOnlyList<string> Affected { get; init; } = [];

    public string Reason { get; init; } = string.Empty;
}
