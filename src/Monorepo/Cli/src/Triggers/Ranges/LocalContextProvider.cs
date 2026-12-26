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
        var branch = repository.Info.IsHeadDetached ? "HEAD" : repository.Head.FriendlyName;
        var isDefaultBranch = branch == defaultBranch?.Name;
        var notes = GetNotes(repository);

        // The default branch would be HEAD itself, and nothing would run. The first push of it starts everything.
        if (isDefaultBranch && baseRevision is null && !repository.HasRemoteBranch(branch))
        {
            var unknownRange = new CommitRange(null, head.Sha) { UnknownReason = $"there is no 'origin/{branch}' to compare with" };
            return new TriggerContext(TriggerKind.Push, unknownRange) { Branch = branch, IsLocal = true, Notes = notes };
        }

        var (baseName, baseCommit) = GetBase(repository, baseRevision, defaultBranch);

        var comparedWith = baseRevision ?? (repository.HasRemoteBranch(baseName) ? $"origin/{baseName}" : baseName);
        var range = repository.FindRange((comparedWith, baseCommit), head, notes)
            ?? throw new TriggerException($"HEAD and '{comparedWith}' have no commit in common.");

        // Git refuses to push this. Mostly a pull comes next, which keeps the range, so everything would be too much here.
        if (isDefaultBranch && baseRevision is null && !repository.IsAncestor(baseCommit, head))
        {
            notes.Add($"'{comparedWith}' has commits that '{branch}' does not have, and they are not in the plan. Pull them to see what a push starts; a forced push starts everything.");
        }

        return isDefaultBranch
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
        const string localPrefix = "refs/heads/";
        const string remotePrefix = "refs/remotes/";

        if (FindReference(localPrefix) is { } localBranch)
        {
            return localBranch;
        }

        return FindReference(remotePrefix) is { } remoteBranch
            && repository.Network.Remotes.FirstOrDefault(remote => remoteBranch.StartsWith($"{remote.Name}/", StringComparison.Ordinal)) is { } remote
            && remoteBranch != $"{remote.Name}/HEAD"
                ? remoteBranch[(remote.Name.Length + 1)..]
                : null;

        // A branch has several names: 'refs/heads/main', 'heads/main' and 'main'.
        string? FindReference(string prefix)
        {
            // Asking for a name that cannot be one, such as 'main~1', throws.
            return new[] { revision, $"refs/{revision}", prefix + revision }
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && Reference.IsValidName(name) && repository.Refs[name] is not null)
                .Select(name => name[prefix.Length..])
                .FirstOrDefault();
        }
    }

    private static List<string> GetNotes(IRepository repository)
    {
        var status = repository.RetrieveStatus(new StatusOptions { IncludeUntracked = true, IncludeIgnored = false, ExcludeSubmodules = true });

        return status.IsDirty
            ? ["There are uncommitted changes. They are not in the plan, which is made of commits only."]
            : [];
    }
}
