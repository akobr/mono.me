using System.Collections.Generic;
using System.Linq;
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
    IReadOnlyDictionary<string, EventCoverage> Coverages)
{
    /// <summary>
    /// Reads the configuration, the items and the dependencies of a commit, and checks them.
    /// </summary>
    /// <exception cref="TriggerException">The commit has no configuration, or one that is not valid.</exception>
    public static TriggerPlannerInput Create(TriggerContext context, ChangeSet changes, ICommitSnapshot snapshot, IEnumerable<IDependencyProvider> dependencyProviders)
    {
        var json = snapshot.ReadText(Constants.MONOREPO_CONFIG_JSON)
            ?? throw new TriggerException($"The commit {context.Range.Head} has no {Constants.MONOREPO_CONFIG_JSON}.");

        var configuration = TriggersConfigurationReader.Read(json);
        var items = RepositoryItems.Create(snapshot, configuration);
        var graph = DependencyGraph.Create(new DependencySource(snapshot, configuration, items), dependencyProviders);
        var coverages = configuration.Events.Keys.ToDictionary(name => name, name => EventCoverage.Create(name, configuration, items));

        var errors = TriggersConfigurationValidator.Validate(configuration, snapshot, items, coverages)
            .Concat(graph.Errors.Select(error => $"{Constants.MONOREPO_CONFIG_JSON}: {error}"))
            .ToList();

        return errors.Count > 0
            ? throw new TriggerException(errors)
            : new TriggerPlannerInput(context, changes, snapshot, configuration, items, graph, coverages);
    }
}
