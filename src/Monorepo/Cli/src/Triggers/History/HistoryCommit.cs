using System;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// A commit of a step.
/// </summary>
/// <param name="Id">The hash.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Author">The name of the author.</param>
/// <param name="Written">When the author wrote it.</param>
/// <param name="Committed">When it became this commit: after a rebase, that is much later than it was written.</param>
public sealed record HistoryCommit(string Id, string Subject, string Author, DateTimeOffset Written, DateTimeOffset Committed)
{
    /// <summary>
    /// Gets the type of a conventional commit; null for any other commit.
    /// </summary>
    public string? Type { get; init; }
}
