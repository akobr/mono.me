using System;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// Reads the range of a workflow run of GitHub Actions, from its variables, the payload of the event and the checked-out commit.
/// </summary>
public sealed class GitHubActionsContextProvider(IFileSystem fileSystem, IProcessEnvironment environment) : ITriggerContextProvider
{
    private const string BRANCH_PREFIX = "refs/heads/";

    /// <summary>
    /// Determines whether this process runs in a job of GitHub Actions.
    /// </summary>
    public static bool IsActive(IProcessEnvironment environment)
    {
        return string.Equals(environment.GetVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);
    }

    public TriggerContext GetContext(IRepository repository, string? baseRevision)
    {
        if (baseRevision is not null)
        {
            throw new TriggerException("--base is only for a local run; in GitHub Actions the event decides the range.");
        }

        var eventName = GetVariable("GITHUB_EVENT_NAME");

        if (eventName is not ("pull_request" or "push"))
        {
            throw new TriggerException($"The event '{eventName}' of GitHub Actions is not supported; a trigger is a commit in a pull request (pull_request) or on a branch (push).");
        }

        using var payload = ReadPayload();
        repository.EnsureFullHistory();

        var head = repository.Head.Tip;
        var runCommit = GetVariable("GITHUB_SHA");

        if (head is null || !head.Sha.Equals(runCommit, StringComparison.OrdinalIgnoreCase))
        {
            throw new TriggerException($"The checked-out commit is {head?.Sha ?? "missing"}, but the workflow runs for {runCommit}. Use actions/checkout without a 'ref'.");
        }

        return eventName is "pull_request"
            ? GetPullRequest(payload.RootElement, head)
            : GetPush(payload.RootElement, repository, head);
    }

    private static TriggerContext GetPullRequest(JsonElement payload, Commit head)
    {
        // GitHub runs a pull request on the merge of its target (the first parent) and its source (the second one). The target
        // in the payload can be older than the one that was merged, so only the parents give the changes of the pull request.
        var parents = head.Parents.ToList();

        if (parents.Count != 2)
        {
            throw new TriggerException($"The checked-out commit {head.Sha} is not the merge commit of the pull request. Use actions/checkout without a 'ref'.");
        }

        var pullRequest = Get(payload, "pull_request");

        return new TriggerContext(TriggerKind.PullRequest, new CommitRange(parents[0].Sha, head.Sha) { LastCommit = parents[1].Sha })
        {
            Source = GetText(Get(pullRequest, "head"), "ref"),
            Target = GetText(Get(pullRequest, "base"), "ref"),
        };
    }

    private static TriggerContext GetPush(JsonElement payload, IRepository repository, Commit head)
    {
        var reference = GetText(payload, "ref");

        if (!reference.StartsWith(BRANCH_PREFIX, StringComparison.Ordinal))
        {
            throw new TriggerException($"The push of '{reference}' is not supported; a trigger is a commit on a branch.");
        }

        var branch = reference[BRANCH_PREFIX.Length..];

        if (payload.TryGetProperty("deleted", out var deleted) && deleted.ValueKind is JsonValueKind.True)
        {
            return new TriggerContext(TriggerKind.Push, new CommitRange(head.Sha, head.Sha))
            {
                Branch = branch,
                Notes = [$"The push deleted the branch '{branch}'."],
            };
        }

        var before = GetText(payload, "before");
        var baseCommit = repository.FindCommit(before);

        if (baseCommit is not null && repository.IsAncestor(baseCommit, head))
        {
            return new TriggerContext(TriggerKind.Push, new CommitRange(baseCommit.Sha, head.Sha)) { Branch = branch };
        }

        var reason = before.All(character => character == '0')
            ? $"the branch '{branch}' is new"
            : $"the history of '{branch}' was rewritten: {Shorten(before)} is not in it any more";

        var defaultBranch = GetText(Get(payload, "repository"), "default_branch");

        // On the default branch the merge base would be the head itself, and nothing would run.
        if (branch != defaultBranch
            && repository.FindDefaultBranch(defaultBranch) is { } target
            && repository.ObjectDatabase.FindMergeBase(target.Tip, head) is { } mergeBase)
        {
            return new TriggerContext(TriggerKind.Push, new CommitRange(mergeBase.Sha, head.Sha))
            {
                Branch = branch,
                Notes = [$"The changes since '{defaultBranch}' count, because {reason}."],
            };
        }

        return new TriggerContext(TriggerKind.Push, new CommitRange(null, head.Sha) { UnknownReason = reason }) { Branch = branch };
    }

    private static string Shorten(string commit)
    {
        return commit.Length > 7 ? commit[..7] : commit;
    }

    private static JsonElement Get(JsonElement element, string name)
    {
        return element.ValueKind is JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value
            : throw new TriggerException($"The payload of the event has no '{name}'.");
    }

    private static string GetText(JsonElement element, string name)
    {
        return Get(element, name).GetString()
            ?? throw new TriggerException($"The payload of the event has no '{name}'.");
    }

    private JsonDocument ReadPayload()
    {
        var path = GetVariable("GITHUB_EVENT_PATH");

        try
        {
            return JsonDocument.Parse(fileSystem.File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is JsonException or System.IO.IOException)
        {
            throw new TriggerException($"The payload of the event cannot be read from '{path}': {exception.Message}");
        }
    }

    private string GetVariable(string name)
    {
        return environment.GetVariable(name) is { Length: > 0 } value
            ? value
            : throw new TriggerException($"The variable {name} of GitHub Actions is not set.");
    }
}
