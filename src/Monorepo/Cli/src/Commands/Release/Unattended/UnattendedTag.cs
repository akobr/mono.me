using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// Creates the tag of a merged release commit without a question, and pushes it.
/// </summary>
public sealed class UnattendedTag(
    PlainOutput output,
    ICommandContext context,
    IGitRepositoryService repositoryService,
    ReleaseHistory history,
    GitCommandLine git,
    IHostApplicationLifetime lifetime)
    : UnattendedOperation(output, lifetime)
{
    private string RepositoryPath => context.Repository.Record.Path;

    /// <param name="requestedTag">The name of the tag, or null for the newest release commit.</param>
    /// <param name="remote">The name of the remote.</param>
    /// <param name="isDryRun">Only check and show the tag.</param>
    public Task<int> ExecuteAsync(string? requestedTag, string remote, bool isDryRun)
    {
        return RunAsync(() => TagAsync(requestedTag, remote, isDryRun));
    }

    private async Task TagAsync(string? requestedTag, string remote, bool isDryRun)
    {
        using var repository = repositoryService.BuildRepository();
        var branch = ReleaseChecks.GetReleaseBranch(repository, history);

        var releases = repository.Head.Tip.GetReleaseCommits().ToList();
        var (commit, tag) = releases.FirstOrDefault(release => requestedTag is null || release.Tag == requestedTag);

        if (commit is null)
        {
            throw requestedTag is null
                ? ReleaseStoppedException.NothingToDo($"Nothing to tag: there is no release commit in '{branch}'.")
                : ReleaseStoppedException.WrongInput($"There is no release commit for '{requestedTag}' in '{branch}', or it was reverted. Its message has to be 'release: release of {requestedTag}'. Is it merged, and is the clone up to date?");
        }

        var (refs, tip) = await ReleaseChecks.ReadRemoteAsync(repository, git, RepositoryPath, remote, branch, isForPush: true);

        if (requestedTag is null)
        {
            WarnAboutOtherReleases(repository, releases, tag, refs);
        }

        await EnsureIsPushedAsync(repository, commit, tag, remote, branch, tip);

        var localTag = repository.Tags.FirstOrDefault(existing => existing.FriendlyName.EqualsOrdinalIgnoreCase(tag));
        var localCommit = localTag?.PeeledTarget.Sha;

        if (localCommit is not null && localCommit != commit.Sha)
        {
            throw ReleaseStoppedException.WrongInput($"The tag '{localTag!.FriendlyName}' is already at another commit in this clone: {localCommit[..7]}, and the release commit is {commit.Sha[..7]}.");
        }

        if (ReleaseChecks.FindInTheWay(refs.Tags.Keys, tag) is { } existingTag)
        {
            throw refs.Tags[existingTag] == commit.Sha && existingTag.EqualsOrdinalIgnoreCase(tag)
                ? ReleaseStoppedException.NothingToDo($"Nothing to tag: '{tag}' is already on '{remote}'.")
                : ReleaseStoppedException.WrongInput($"The tag '{tag}' cannot be created, because '{existingTag}' is already on '{remote}' at commit {refs.Tags[existingTag][..7]}. The release commit is {commit.Sha[..7]}.");
        }

        // Two pull requests of releases can be open, and the older one can be merged as the last one. The newer one may still wait for
        // its tag. When its tag is at another commit, such as after a rebase, it is no release of this branch.
        var allReleases = refs.Tags
            .Select(existing => (existing.Key, existing.Value))
            .Concat(releases
                .Where(release => !refs.Tags.Keys.Contains(release.Tag, StringComparer.OrdinalIgnoreCase))
                .Select(release => (release.Tag, release.Commit.Sha)));

        if (FindHigherRelease(repository, tag, commit, allReleases) is var (higherTag, higherId))
        {
            throw ReleaseStoppedException.WrongInput($"The release {tag} cannot have a tag. Its commit {commit.Sha[..7]} comes after the higher release {higherTag} (commit {higherId[..7]}), so it has the changes of that one too. Take one of them back: revert its commit, and delete its tag when it has one.");
        }

        if (localTag is null && ReleaseChecks.FindInTheWay(repository.Tags.Select(existing => existing.FriendlyName), tag) is { } tagInTheWay)
        {
            throw ReleaseStoppedException.WrongInput($"The tag '{tag}' cannot be created, because '{tagInTheWay}' exists in this clone.");
        }

        if (isDryRun)
        {
            Output.WriteLine($"Commit {commit.Sha[..7]} would get the tag {tag}, here and on '{remote}'.");
            Output.WriteLine("Dry run: nothing has been changed.");
            return;
        }

        // First the remote, so a push that is refused leaves the clone as it was. A tag of this clone can have a message, which
        // is in an object of its own.
        Output.WriteLine($"Pushing to '{remote}'...");

        try
        {
            await git.PushAsync(RepositoryPath, remote, ((GitObject?)localTag?.Annotation ?? commit, $"refs/tags/{tag}"));
        }
        catch (OperationCanceledException)
        {
            throw ReleaseStoppedException.Aborted($"Stopped during the push, so the tag '{tag}' can be on '{remote}' or not. Run the command again: it pushes the tag when it is missing.");
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput(exception.IsPushUncertain
                ? $"The push to '{remote}' failed, and the remote cannot be read now, so the tag '{tag}' can be there or not. Run the command again: it pushes the tag when it is missing.\n{exception.Message}"
                : $"The tag '{tag}' could not be pushed to '{remote}'. Nothing has changed.\n{exception.Message}");
        }

        Output.WriteLine($"Tagged commit {commit.Sha[..7]} as {tag} on '{remote}'.");

        if (localTag is null)
        {
            CreateLocalTag(repository, tag, commit);
        }
    }

    // A run sees only the release that was merged last. When two of them are merged shortly after each other, nobody would notice
    // that one has no tag.
    private void WarnAboutOtherReleases(IRepository repository, IEnumerable<(Commit Commit, string Tag)> releases, string tag, RemoteRefs refs)
    {
        var tags = refs.Tags.Select(existing => (existing.Key, existing.Value)).ToList();
        var others = releases
            .DistinctBy(release => release.Tag, StringComparer.OrdinalIgnoreCase)
            .Where(release => !release.Tag.EqualsOrdinalIgnoreCase(tag)
                && !refs.Tags.Keys.Contains(release.Tag, StringComparer.OrdinalIgnoreCase)
                && FindHigherRelease(repository, release.Tag, repository.Head.Tip, tags) is null)
            .Select(release => $"- {release.Tag} (commit {release.Commit.Sha[..7]})")
            .ToList();

        if (others.Count > 0)
        {
            Output.WriteWarning($"These releases have no tag yet. Create each one with 'mrepo release tag <tag> --yes':\n{string.Join('\n', others)}");
        }
    }

    /// <summary>
    /// Finds a release of the same item with a higher version in the history of a commit. Another branch can have one too, such as a
    /// beta, and it says nothing about this history.
    /// </summary>
    private static (string Tag, string CommitId)? FindHigherRelease(IRepository repository, string tag, Commit head, IEnumerable<(string Tag, string CommitId)> releases)
    {
        // The last part is the version, such as 'v.1.1.0'.
        var prefix = tag[..(tag.LastIndexOf('/') + "/v.".Length)];
        VersionText.TryParse(tag[prefix.Length..], out var version);

        return releases
            .Where(release => release.Tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && VersionText.TryParse(release.Tag[prefix.Length..], out var other)
                && other.ComparePrecedenceTo(version) > 0
                && IsInHistory(release.CommitId))
            .Select(release => ((string Tag, string CommitId)?)release)
            .FirstOrDefault();

        bool IsInHistory(string id)
        {
            return repository.Lookup<Commit>(id) is { } commit && repository.ObjectDatabase.FindMergeBase(commit, head) == commit;
        }
    }

    // The tag would be the only way to a commit that the branch of the others does not have.
    private async Task EnsureIsPushedAsync(IRepository repository, Commit commit, string tag, string remote, string branch, string tip)
    {
        // The remote can be ahead of this clone. The last fetch would not tell the truth: the history can be another one since then.
        if (repository.Lookup<Commit>(tip) is null)
        {
            await git.FetchPushedCommitsAsync(RepositoryPath, remote, branch);
        }

        if (repository.Lookup<Commit>(tip) is not { } remoteCommit || repository.ObjectDatabase.FindMergeBase(commit, remoteCommit) != commit)
        {
            throw ReleaseStoppedException.WrongInput($"The release commit {commit.Sha[..7]} of '{tag}' is not in '{branch}' on '{remote}'. Merge or push it first.");
        }
    }
}
