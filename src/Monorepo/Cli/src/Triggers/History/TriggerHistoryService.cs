using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.Triggers.Snapshots;
using LibGit2Sharp;
using Microsoft.Extensions.Logging;

namespace _42.Monorepo.Cli.Triggers.History;

public sealed class TriggerHistoryService(
    IGitRepositoryService repositoryService,
    IChangeDetector changeDetector,
    IEnumerable<IDependencyProvider> dependencyProviders,
    ILogger<TriggerHistoryService> logger)
    : ITriggerHistoryService
{
    public TriggerHistory Replay(HistoryRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            using var repository = repositoryService.DiscoverRepository();

            try
            {
                return Replay(repository, request, cancellationToken);
            }
            catch (LibGit2SharpException exception) when (IsPartialClone(repository))
            {
                throw new TriggerException($"The git repository cannot be read: {exception.Message} It is a partial clone, which does not have the files of old commits. Get them with 'git fetch --refetch --no-filter'.");
            }
        }
        catch (LibGit2SharpException exception)
        {
            // Also git reads some commits that the library refuses, such as one with a malformed e-mail. The message has no hash.
            throw new TriggerException($"The git repository cannot be read: {exception.Message.TrimEnd('.')}. 'git fsck' finds what is wrong with it.");
        }
    }

    private static TriggerContext CreateContext(IRepository repository, HistoryRequest request, HistorySelection selection, List<string> notes)
    {
        // Every step has its own range.
        var range = new CommitRange(selection.From?.Tip.Sha, selection.To.Tip.Sha);

        if (request.Kind is TriggerKind.Push)
        {
            return new TriggerContext(TriggerKind.Push, range) { Branch = GetBranchName(request.Branch) ?? GetDefaultBranch("--branch") };
        }

        var target = GetBranchName(request.Target) ?? GetDefaultBranch("--target");
        var source = GetBranchName(request.Source) ?? FindSource();

        // The commits of the target itself came from pull requests, but nobody knows from which branches.
        if (source is null || (request.Source is null && source == target))
        {
            source = null;
            notes.Add("The source branch is not known, so an event with a condition on it does not start. Name it with --source <name>.");
        }

        return new TriggerContext(TriggerKind.PullRequest, range) { Source = source, Target = target };

        // The conditions of an event know no 'origin/main'. A branch that is gone keeps the name that somebody wrote.
        string? GetBranchName(string? name)
        {
            return name is null ? null : repository.FindBranchName(name) ?? name;
        }

        // To no branch, nothing would start, and the history would look quiet.
        string GetDefaultBranch(string option)
        {
            return repository.FindDefaultBranch()?.Name
                ?? throw new TriggerException($"The default branch is unknown: there is no origin/HEAD, main or master. Name the branch: {option} <name>.");
        }

        string? FindSource()
        {
            if (selection.To.Name != "HEAD")
            {
                return repository.FindBranchBehindTag(selection.To.Name) is null ? repository.FindBranchName(selection.To.Name) : null;
            }

            return repository.Info.IsHeadDetached ? null : repository.Head.FriendlyName;
        }
    }

    private static (ChangeSet Changes, IReadOnlyList<string> Notes) RemoveKnownCommits(ChangeSet changes, HistorySelection selection)
    {
        var commits = changes.Commits.Where(commit => selection.Commits.Contains(commit.Id)).ToList();
        var known = changes.Commits.Count - commits.Count;

        if (known < 1)
        {
            return (changes, []);
        }

        // The branch was updated: its merge commit brings in what is already on the other side, and nothing starts for it again.
        var files = commits.SelectMany(commit => commit.Files).ToHashSet(StringComparer.Ordinal);

        return (
            new ChangeSet(changes.Files.Where(files.Contains).ToList(), commits),
            [$"It merges {known} {(known == 1 ? "commit" : "commits")} that '{selection.From?.Name}' already has. What {(known == 1 ? "it" : "they")} changed does not count here."]);
    }

    private static HistoryCommit CreateCommit(IRepository repository, RangeCommit rangeCommit, List<string> notes)
    {
        var commit = repository.Lookup<Commit>(rangeCommit.Id);

        try
        {
            return new HistoryCommit(commit.Sha, rangeCommit.Subject, commit.Author.Name, commit.Author.When, commit.Committer.When) { Type = rangeCommit.Type };
        }
        catch (ArgumentOutOfRangeException)
        {
            // Git takes a year after 9999 and a time zone of 15 hours. The library then reads neither the author nor the dates.
            notes.Add($"The author and the dates of {ReasonText.Shorten(commit.Sha)} cannot be read.");
            return new HistoryCommit(commit.Sha, rangeCommit.Subject, "unknown", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch) { Type = rangeCommit.Type };
        }
    }

    private static IEnumerable<string> FindUnknownNames(HistoryFilter filter, IReadOnlyList<HistoryStep> steps)
    {
        var planned = steps.Where(step => step.Plan is not null).ToList();

        if (planned.Count < 1)
        {
            yield break;
        }

        // The others can have it.
        var range = planned.Count < steps.Count ? "the range that can be planned" : "the range";

        if (filter.Item is not null && !planned.Any(step => step.AllItems.Any(filter.Contains)))
        {
            yield return $"No commit of {range} has the item '{filter.Item}'.";
        }

        if (filter.Event is not null
            && !planned.Any(step => step.Started.Any(started => started.Planned.Event == filter.Event)
                || step.Plan!.Skipped.Any(skipped => skipped.Event == filter.Event)))
        {
            yield return $"No commit of {range} declares the event '{filter.Event}'.";
        }
    }

    // Such a clone gets the missing objects from its remote when git needs them. This tool works without a network.
    private static bool IsPartialClone(IRepository repository)
    {
        return repository.Config.Any(entry => entry.Key.StartsWith("remote.", StringComparison.OrdinalIgnoreCase)
            && entry.Key.EndsWith(".promisor", StringComparison.OrdinalIgnoreCase)
            && entry.Value.Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    private TriggerHistory Replay(IRepository repository, HistoryRequest request, CancellationToken cancellationToken)
    {
        var selection = HistorySelection.Create(repository, request);
        var notes = new List<string>(selection.Notes);
        var context = CreateContext(repository, request, selection, notes);
        var cache = new GitObjectCache(repository);
        var steps = new List<HistoryStep>();

        foreach (var range in selection.Steps)
        {
            var step = CreateStep(repository, context with { Range = range }, selection, cache, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            // Neighbours mostly have the same items. A list for each would be most of the memory that a long history needs.
            steps.Add(steps.Count > 0 && step.AllItems.SequenceEqual(steps[^1].AllItems) ? step with { AllItems = steps[^1].AllItems } : step);
        }

        notes.AddRange(FindUnknownNames(request.Filter, steps));

        return new TriggerHistory
        {
            Context = PlanContext.Create(context),
            AsOne = request.AsOne,
            From = selection.From?.Tip.Sha,
            To = selection.To.Tip.Sha,
            Filter = request.Filter,
            Notes = notes,
            Replayed = steps.Count,
            Unplanned = steps.Count(step => step.Plan is null),
            Steps = steps.Where(request.Filter.Matches).ToList(),
        };
    }

    private HistoryStep CreateStep(IRepository repository, TriggerContext context, HistorySelection selection, GitObjectCache cache, CancellationToken cancellationToken)
    {
        cache.StartCommit();
        var range = context.Range;
        var (changes, knownNotes) = RemoveKnownCommits(changeDetector.Detect(repository, range, cancellationToken), selection);
        var notes = new List<string>(knownNotes);
        var snapshot = new GitCommitSnapshot(repository.Lookup<Commit>(range.Head), cache);

        var step = new HistoryStep(range.Base, range.Head)
        {
            Commits = changes.Commits.Select(commit => CreateCommit(repository, commit, notes)).ToList(),
            ChangedFiles = range.Base is null ? snapshot.Files : changes.Files,
            Notes = notes,
        };

        try
        {
            var input = TriggerPlannerInput.Create(context, changes, snapshot, dependencyProviders);
            var plan = TriggerPlanner.CreatePlan(input);

            return step with
            {
                Plan = plan,
                Started = plan.Stages
                    .OrderBy(stage => stage.Key, StringComparer.Ordinal)
                    .SelectMany(stage => stage.Value)
                    .Select(planned => new StartedEvent(planned, input.Coverages[planned.Event].Find(planned.Item)!.CoveredItems))
                    .ToList(),
                AllItems = input.Items.All.Select(item => item.Path).ToList(),
            };
        }
        catch (TriggerException exception)
        {
            // An old commit without mrepo.json, or with one that is not valid (any more), is a part of the history too.
            return step with { Errors = exception.Messages };
        }
        catch (Exception exception) when (exception is not (LibGit2SharpException or OutOfMemoryException))
        {
            // A defect of this tool that only one odd commit shows must not take all the others away. Only the log has its place.
            logger.LogError(exception, "The commit {commit} cannot be planned.", range.Head);
            return step with { Errors = [$"mrepo itself failed at this commit, please report it with the log of mrepo: {exception.GetType().Name}: {exception.Message}"] };
        }
    }
}
