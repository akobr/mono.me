using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// What happened in git: a pull request, or a push to a branch.
/// </summary>
public sealed record TriggerContext(TriggerKind Kind, CommitRange Range)
{
    /// <summary>
    /// Gets the source branch of a pull request.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Gets the target branch of a pull request.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>
    /// Gets the branch of a push.
    /// </summary>
    public string? Branch { get; init; }

    /// <summary>
    /// Gets a value indicating whether nothing happened yet: the plan shows what a CI system would do.
    /// </summary>
    public bool IsLocal { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];
}
