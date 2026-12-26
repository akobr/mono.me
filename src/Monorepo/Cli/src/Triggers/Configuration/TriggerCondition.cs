using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// An entry of <c>on</c>. A filter that is null allows everything.
/// </summary>
public sealed record TriggerCondition(TriggerKind Kind)
{
    public IReadOnlyList<GlobPattern>? Source { get; init; }

    public IReadOnlyList<GlobPattern>? Target { get; init; }

    public IReadOnlyList<GlobPattern>? Branches { get; init; }

    public IReadOnlyList<string>? CommitTypes { get; init; }
}
