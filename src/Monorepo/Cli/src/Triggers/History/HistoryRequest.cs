namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// Which commits to replay, and as what.
/// </summary>
public sealed record HistoryRequest
{
    /// <summary>
    /// Gets the range as <c>from..to</c>; null for the commits that the default branch does not have.
    /// </summary>
    public string? Range { get; init; }

    public TriggerKind Kind { get; init; } = TriggerKind.Push;

    /// <summary>
    /// Gets the branch of the pushes; null for the default branch.
    /// </summary>
    public string? Branch { get; init; }

    /// <summary>
    /// Gets the target branch of the pull requests; null for the default branch.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>
    /// Gets the source branch of the pull requests; null for the one that the range ends with.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Gets a value indicating whether the whole range is one push or pull request.
    /// </summary>
    public bool AsOne { get; init; }

    public HistoryFilter Filter { get; init; } = new();
}
