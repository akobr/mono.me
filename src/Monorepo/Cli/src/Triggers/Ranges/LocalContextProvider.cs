using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// Shows before a push what will run after it: on the default branch as a push, on any other as a pull request.
/// </summary>
public sealed class LocalContextProvider : ITriggerContextProvider
{
    public TriggerContext GetContext(IRepository repository, string? baseRevision)
    {
        repository.EnsureFullHistory();

        var head = repository.Head.Tip
            ?? throw new TriggerException("The repository has no commit yet.");

        var defaultBranch = repository.FindDefaultBranch();
        var (baseName, baseCommit) = GetBase(repository, baseRevision, defaultBranch);

        var mergeBase = repository.ObjectDatabase.FindMergeBase(baseCommit, head)
            ?? throw new TriggerException($"HEAD and '{baseRevision ?? baseName}' have no commit in common.");

        var branch = repository.Info.IsHeadDetached ? "HEAD" : repository.Head.FriendlyName;
        var range = new CommitRange(mergeBase.Sha, head.Sha);
        var notes = GetNotes(repository);

        return branch == defaultBranch?.Name
            ? new TriggerContext(TriggerKind.Push, range) { Branch = branch, IsLocal = true, Notes = notes }
            : new TriggerContext(TriggerKind.PullRequest, range) { Source = branch, Target = baseName, IsLocal = true, Notes = notes };
    }

    private static (string Name, Commit Tip) GetBase(IRepository repository, string? baseRevision, (string Name, Commit Tip)? defaultBranch)
    {
        if (baseRevision is null)
        {
            return defaultBranch
                ?? throw new TriggerException("The default branch is unknown: there is no origin/HEAD, main or master. Name the commit to compare with: --base <revision>.");
        }

        var commit = repository.FindCommit(baseRevision)
            ?? throw new TriggerException($"'{baseRevision}' is no commit of this repository.");

        // 'origin/feat/a' as the base is a pull request to 'feat/a'. A plain commit says nothing about the target.
        return (FindBranchName(repository, baseRevision) ?? defaultBranch?.Name ?? baseRevision, commit);
    }

    private static string? FindBranchName(IRepository repository, string revision)
    {
        if (HasReference($"refs/heads/{revision}"))
        {
            return revision;
        }

        var remote = repository.Network.Remotes.FirstOrDefault(remote => revision.StartsWith($"{remote.Name}/", StringComparison.Ordinal));

        return remote is not null && revision != $"{remote.Name}/HEAD" && HasReference($"refs/remotes/{revision}")
            ? revision[(remote.Name.Length + 1)..]
            : null;

        // Asking for a name that cannot be one, such as 'main~1', throws.
        bool HasReference(string name)
        {
            return Reference.IsValidName(name) && repository.Refs[name] is not null;
        }
    }

    private static List<string> GetNotes(IRepository repository)
    {
        var status = repository.RetrieveStatus(new StatusOptions { IncludeUntracked = false, ExcludeSubmodules = true });

        return status.IsDirty
            ? ["There are uncommitted changes. They are not in the plan, which is made of commits only."]
            : [];
    }
}
