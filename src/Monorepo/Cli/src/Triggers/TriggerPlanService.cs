using System.Collections.Generic;
using _42.Monorepo.Cli.Operations;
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
            var snapshot = new GitCommitSnapshot(repository.Lookup<Commit>(context.Range.Head), new GitObjectCache(repository));
            return TriggerPlanner.CreatePlan(TriggerPlannerInput.Create(context, changes, snapshot, dependencyProviders));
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
