using System.Collections.Generic;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// Everything a plan is made of.
/// </summary>
internal sealed record TriggerPlannerInput(
    TriggerContext Context,
    ChangeSet Changes,
    ICommitSnapshot Snapshot,
    TriggersConfiguration Configuration,
    RepositoryItems Items,
    DependencyGraph Graph,
    IReadOnlyDictionary<string, EventCoverage> Coverages);
