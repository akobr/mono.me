using System;
using System.Linq;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Output;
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

        var (commit, tag) = repository
            .GetReleaseCommits(repository.Head.Tip)
            .FirstOrDefault(release => requestedTag is null || release.Tag == requestedTag);

        if (commit is null)
        {
            throw requestedTag is null
                ? ReleaseStoppedException.NothingToDo($"Nothing to tag: there is no release commit in '{branch}'.")
                : ReleaseStoppedException.WrongInput($"There is no release commit for '{requestedTag}' in '{branch}', or it was reverted. Its message has to be 'release: release of {requestedTag}'. Is it merged, and is the clone up to date?");
        }

        var (refs, tip) = await ReleaseChecks.ReadRemoteAsync(repository, git, RepositoryPath, remote, branch);
        EnsureIsPushed(repository, commit, tag, remote, branch, tip);
        await ReleaseChecks.EnsureHasOnePushUrlAsync(git, RepositoryPath, remote);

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

        if (isDryRun)
        {
            Output.WriteLine($"Commit {commit.Sha[..7]} would get the tag {tag}, here and on '{remote}'.");
            Output.WriteLine("Dry run: nothing has been changed.");
            return;
        }

        // First the remote, so a push that is refused leaves the clone as it was. A tag of this clone can have a message, which
        // is in an object of its own.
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
            throw ReleaseStoppedException.WrongInput($"The tag '{tag}' could not be pushed to '{remote}'. Nothing has changed.\n{exception.Message}");
        }

        if (localTag is null)
        {
            repository.Tags.Add(tag, commit);
        }

        Output.WriteLine($"Tagged commit {commit.Sha[..7]} as {tag}, here and on '{remote}'.");
    }

    // The tag would be the only way to a commit that the branch of the others does not have.
    private static void EnsureIsPushed(IRepository repository, Commit commit, string tag, string remote, string branch, string tip)
    {
        // The remote can be ahead of this clone, and then only the last fetch tells what it has.
        var remoteCommit = repository.Lookup<Commit>(tip) ?? repository.Branches[$"{remote}/{branch}"]?.Tip;

        if (remoteCommit is null || repository.ObjectDatabase.FindMergeBase(commit, remoteCommit) != commit)
        {
            throw ReleaseStoppedException.WrongInput($"The release commit {commit.Sha[..7]} of '{tag}' is not in '{branch}' on '{remote}'. Merge or push it first.");
        }
    }
}
