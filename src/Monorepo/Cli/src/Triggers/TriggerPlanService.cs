using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.Triggers.Snapshots;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers;

public sealed class TriggerPlanService(
    IGitRepositoryService repositoryService,
    IProcessEnvironment environment,
    GitHubActionsContextProvider gitHubActions,
    LocalContextProvider local,
    IChangeDetector changeDetector,
    IEnumerable<IDependencyProvider> dependencyProviders)
    : ITriggerPlanService
{
    public TriggerPlan CreatePlan(TriggerContextSource source, string? baseRevision)
    {
        try
        {
            using var repository = repositoryService.BuildRepository();
            var context = GetContextProvider(source).GetContext(repository, baseRevision);
            var changes = changeDetector.Detect(repository, context.Range);

            // The snapshot reads from the open repository, so the plan has to be complete before this method ends.
            return CreatePlan(context, changes, new GitCommitSnapshot(repository.Lookup<Commit>(context.Range.Head)));
        }
        catch (LibGit2SharpException exception)
        {
            throw new TriggerException($"The git repository cannot be read: {exception.Message}");
        }
    }

    public void EnsureCurrent(TriggerPlan plan)
    {
        try
        {
            using var repository = repositoryService.BuildRepository();
            var head = repository.Head.Tip?.Sha;

            if (head != plan.Head)
            {
                throw new TriggerException($"The plan is of the commit {plan.Head}, but {head ?? "none"} is checked out.");
            }
        }
        catch (LibGit2SharpException exception)
        {
            throw new TriggerException($"The git repository cannot be read: {exception.Message}");
        }
    }

    private TriggerPlan CreatePlan(TriggerContext context, ChangeSet changes, ICommitSnapshot snapshot)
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
            : TriggerPlanner.CreatePlan(new TriggerPlannerInput(context, changes, snapshot, configuration, items, graph, coverages));
    }

    private ITriggerContextProvider GetContextProvider(TriggerContextSource source)
    {
        return source switch
        {
            TriggerContextSource.GitHub => gitHubActions,
            TriggerContextSource.Auto when GitHubActionsContextProvider.IsActive(environment) => gitHubActions,
            _ => local,
        };
    }
}
