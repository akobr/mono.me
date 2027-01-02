using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Model.Records;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// Releases the current item without a question. All checks come first. Then the release commit is created without touching a
/// branch or a file, so a push that is refused leaves the clone as it was.
/// </summary>
public sealed class UnattendedRelease(
    PlainOutput output,
    ICommandContext context,
    IFileSystem fileSystem,
    IGitRepositoryService repositoryService,
    ReleaseHistory history,
    GitCommandLine git,
    GitHubCommandLine gitHub,
    IHostApplicationLifetime lifetime)
    : UnattendedOperation(output, lifetime)
{
    private string RepositoryPath => context.Repository.Record.Path;

    public Task<int> ExecuteAsync(ReleaseRequest request)
    {
        return RunAsync(() => ReleaseAsync(request));
    }

    private async Task ReleaseAsync(ReleaseRequest request)
    {
        var item = context.Item;
        var versionFilePath = await GetOwnVersionFileAsync(item);

        using var repository = repositoryService.BuildRepository();
        var branch = ReleaseChecks.GetReleaseBranch(repository, history);
        EnsureNothingElseIsCommitted(repository, versionFilePath);

        var itemName = item.Record.GetHierarchicalName();
        var remoteRefs = await ReadRemoteAsync(repository, request, branch, itemName);
        var releaseCommits = repository.Head.Tip.GetReleaseCommits().ToList();
        var preview = await CreatePreviewAsync(repository, item, versionFilePath, request.Version, releaseCommits);
        EnsureNamesAreFree(repository, remoteRefs, preview, request, releaseCommits);
        EnsureIsInFolders(repository, preview.NotesRepoPath);

        var author = await GetIdentityAsync("GIT_AUTHOR_IDENT");
        var committer = await GetIdentityAsync("GIT_COMMITTER_IDENT");
        var gitHubRepository = request.Publishing is ReleasePublishing.Pr
            ? await FindGitHubRepositoryAsync(request.Remote)
            : null;

        var versionFile = CreateVersionFile(preview);
        var notes = ReleaseHelper.BuildReleaseNotes(preview).ToString() ?? string.Empty;
        ShowRelease(preview, item, branch, request);

        if (request.IsDryRun)
        {
            ShowNotes(notes);
            Output.WriteLine("Dry run: nothing has been changed.");
            return;
        }

        var builder = new ReleaseCommitBuilder(repository);
        builder.SetFile(GetRepositoryPath(versionFilePath), versionFile);
        builder.SetFile(preview.NotesRepoPath, notes);
        var commit = builder.Create(ReleaseCommit.CreateMessage(preview.Tag), author, committer);

        switch (request.Publishing)
        {
            case ReleasePublishing.Push:
                await PushAsync(repository, commit, preview, branch, request.Remote);
                break;

            case ReleasePublishing.Pr:
                await OpenPullRequestAsync(commit, preview, branch, request.Remote, gitHubRepository!);
                break;

            default:
                await CreateBranchAsync(repository, commit, preview.Branch);
                break;
        }
    }

    /// <summary>
    /// Gets the version.json of the item. The version of another item is not taken, because from a wrong folder this would
    /// release much more than somebody expects.
    /// </summary>
    private async Task<string> GetOwnVersionFileAsync(IItem item)
    {
        var record = item.Record;

        if (record.Type is not (RecordType.TopWorkstead or RecordType.Workstead or RecordType.Project))
        {
            throw ReleaseStoppedException.WrongPlace("Only a workstead or a project can be released without questions. Run the command in its folder. The whole repository is released only with questions.");
        }

        var versionFilePath = await item.TryGetVersionFilePathAsync();

        if (string.IsNullOrEmpty(versionFilePath))
        {
            throw ReleaseStoppedException.WrongPlace($"There is no {Constants.VERSION_FILE_NAME} for '{record.RepoRelativePath}', so it cannot be released.");
        }

        var versionFolder = fileSystem.Path.GetDirectoryName(versionFilePath)!;

        if (record.Path.EqualsOrdinalIgnoreCase(versionFolder))
        {
            return versionFilePath;
        }

        var owner = versionFolder.GetRelativePath(RepositoryPath);
        throw ReleaseStoppedException.WrongPlace($"'{record.RepoRelativePath}' has no {Constants.VERSION_FILE_NAME} of its own, so it is released as a part of {(owner is "." ? "the whole repository" : $"'{owner}'. Run the command there")}.");
    }

    private void EnsureNothingElseIsCommitted(LibGit2Sharp.IRepository repository, string versionFilePath)
    {
        // They cannot get into the release commit, but somebody has not finished something here.
        var staged = repository
            .RetrieveStatus(new StatusOptions { Show = StatusShowOption.IndexOnly, IncludeUntracked = false })
            .Select(entry => entry.FilePath)
            .ToList();

        if (staged.Count > 0)
        {
            throw ReleaseStoppedException.WrongInput($"Other changes are staged. Commit or unstage them first:\n{CreateList(staged)}");
        }

        var path = GetRepositoryPath(versionFilePath);

        if (repository.Head.Tip[path] is not { } versionFile)
        {
            throw ReleaseStoppedException.WrongInput($"The file '{path}' is not in the last commit. Commit it first. The letter case of the folder counts too.");
        }

        if (versionFile.Mode is not (Mode.NonExecutableFile or Mode.ExecutableFile))
        {
            throw ReleaseStoppedException.WrongInput($"The file '{path}' is a link in git, and the release would replace it. Make it a file first.");
        }

        if (repository.RetrieveStatus(path) is not FileStatus.Unaltered)
        {
            throw ReleaseStoppedException.WrongInput($"The file '{path}' has changes without a commit. Commit or restore it first.");
        }
    }

    // The release commit is made of the objects of git, where a folder would replace a link or a submodule without a word.
    private static void EnsureIsInFolders(LibGit2Sharp.IRepository repository, string path)
    {
        for (var end = path.IndexOf('/'); end > 0; end = path.IndexOf('/', end + 1))
        {
            var folder = path[..end];

            if (repository.Head.Tip[folder] is { TargetType: not TreeEntryTargetType.Tree })
            {
                throw ReleaseStoppedException.WrongInput($"The file '{path}' cannot be created, because '{folder}' is no folder in git. It is a file, a link or a submodule.");
            }
        }
    }

    /// <returns>The refs of the remote, or null when the clone has no remote at all and nothing would be pushed.</returns>
    private async Task<RemoteRefs?> ReadRemoteAsync(LibGit2Sharp.IRepository repository, ReleaseRequest request, string branch, string itemName)
    {
        if (request.Publishing is ReleasePublishing.Branch && !repository.Network.Remotes.Any())
        {
            return null;
        }

        var remote = request.Remote;
        var (refs, tip) = await ReleaseChecks.ReadRemoteAsync(
            repository, git, RepositoryPath, remote, branch, isForPush: request.Publishing is not ReleasePublishing.Branch);

        if (tip != repository.Head.Tip.Sha)
        {
            var isOnlyAhead = repository.Lookup<Commit>(tip) is { } remoteCommit
                && repository.ObjectDatabase.FindMergeBase(remoteCommit, repository.Head.Tip) == remoteCommit;

            throw ReleaseStoppedException.WrongInput(isOnlyAhead
                ? $"The branch '{branch}' has commits that are not on '{remote}'. Push them first."
                : $"The branch '{branch}' is not at the same commit as on '{remote}', so changes would be missing in the release. Run 'git pull --tags {remote} {branch}' first.");
        }

        EnsureHasTagsOfRemote(repository, refs, remote, ReleasePreview.GetTagPrefix(itemName));
        return refs;
    }

    // The last release is found by the tags of this clone.
    private static void EnsureHasTagsOfRemote(LibGit2Sharp.IRepository repository, RemoteRefs refs, string remote, string tagPrefix)
    {
        var localTags = repository.Tags
            .Where(tag => tag.FriendlyName.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase))
            .ToLookup(tag => tag.FriendlyName, tag => tag.PeeledTarget.Sha, StringComparer.OrdinalIgnoreCase);
        var remoteTags = refs.Tags
            .Where(tag => tag.Key.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)
                && VersionText.TryParse(tag.Key[tagPrefix.Length..], out _))
            .ToList();

        var missingTags = remoteTags.Where(tag => !localTags.Contains(tag.Key)).Select(tag => tag.Key).ToList();

        if (missingTags.Count > 0)
        {
            throw ReleaseStoppedException.WrongInput($"The clone does not have all tags of '{remote}', so the last release would be a wrong one. Run 'git fetch --tags {remote}' first. Missing:\n{CreateList(missingTags)}");
        }

        var movedTags = remoteTags.Where(tag => !localTags[tag.Key].Contains(tag.Value)).Select(tag => tag.Key).ToList();

        if (movedTags.Count > 0)
        {
            throw ReleaseStoppedException.WrongInput($"Some tags are at another commit than on '{remote}', so the changes since the last release would be wrong ones. Run 'git fetch --tags --force {remote}' to take the ones of the remote. Different:\n{CreateList(movedTags)}");
        }
    }

    private async Task<ReleasePreview> CreatePreviewAsync(
        LibGit2Sharp.IRepository repository,
        IItem item,
        string versionFilePath,
        VersionTemplate? requestedVersion,
        IReadOnlyList<(Commit Commit, string Tag)> releaseCommits)
    {
        var allReleases = await item.GetAllReleasesAsync();
        var releasesOfThisBranch = ReleaseHistory.GetReleasesOfThisBranch(repository, allReleases);
        var lastOfThisBranch = releasesOfThisBranch is [var last, ..] ? last : null;
        var basis = history.Read(repository, allReleases, item.Record.RepoRelativePath);
        var definedVersion = await item.TryGetDefinedVersionAsync();
        CheckLastReleaseIsTagged(repository, item.Record, lastOfThisBranch, releaseCommits, requestedVersion);
        var version = requestedVersion ?? CalculateVersion(repository, item.Record, basis, releasesOfThisBranch, definedVersion);

        if (lastOfThisBranch is not null && version.Version.ComparePrecedenceTo(lastOfThisBranch.Version) <= 0)
        {
            throw ReleaseStoppedException.WrongInput($"The version {version.Version} is not higher than the last release {lastOfThisBranch.Version}.");
        }

        return new ReleasePreview
        {
            ItemName = item.Record.GetHierarchicalName(),
            VersionDefinition = version,
            DefinedVersionText = ReleaseHelper.ReadVersionText(versionFilePath, fileSystem) ?? definedVersion?.Template,
            VersionFileFullPath = versionFilePath,
            PreviousRelease = basis.LastRelease,
            ChangesSinceLastRelease = basis.Changes,
            ChangesSinceStableRelease = basis.ChangesSinceStable,
        };
    }

    /// <summary>
    /// Calculates the version, and refuses every case in which a person would have to decide.
    /// </summary>
    private VersionTemplate CalculateVersion(
        LibGit2Sharp.IRepository repository,
        IRecord record,
        ReleaseBasis basis,
        IReadOnlyList<IRelease> releasesOfThisBranch,
        IVersionTemplate? definedVersion)
    {
        var (folder, changes) = (record.RepoRelativePath, basis.Changes);

        if (basis.LastRelease is not { } lastRelease)
        {
            throw ReleaseStoppedException.WrongInput($"'{folder}' has no release yet. Say its first version, for example: --version {definedVersion?.Template ?? Constants.DEFAULT_INITIAL_VERSION}");
        }

        if (releasesOfThisBranch is not [var lastOfThisBranch, ..] || lastRelease != lastOfThisBranch)
        {
            throw ReleaseStoppedException.WrongInput($"The last release {lastRelease.Version} is not in the history of this branch, so the next version cannot be calculated. Say it with --version.");
        }

        if (changes.IsEmpty
            || (changes.Greatest is ReleaseChange.None
                && changes.Harmless.Count < 1
                && changes.Unknown.All(commit => IsOnlyMerge(repository, commit, folder))
                && !history.HasChangesOfOtherReleases(releasesOfThisBranch, folder, changes)))
        {
            throw ReleaseStoppedException.NothingToDo($"Nothing to release: no commit has changed '{folder}' since {lastRelease.Version}.");
        }

        if (changes.Greatest is ReleaseChange.None)
        {
            throw changes.Harmless.Count > 0
                ? ReleaseStoppedException.NothingToDo($"Nothing to release: the changes of '{folder}' since {lastRelease.Version} do not affect the version ({changes.Harmless.Count} harmless, {changes.Unknown.Count} unknown).")
                : ReleaseStoppedException.WrongInput($"All changes of '{folder}' since {lastRelease.Version} are unknown ({changes.Unknown.Count}), so the next version cannot be calculated. Say it with --version.");
        }

        if (basis.IsAfterPrerelease)
        {
            var finalVersion = lastRelease.Version.GetNextStable(basis.LastStableRelease?.Version, basis.ChangesSinceStable.Greatest);
            throw ReleaseStoppedException.WrongInput($"The last release {lastRelease.Version} is a prerelease, and only you know if the next one is final. Use '--version {finalVersion}' for the final version, or say the next prerelease.");
        }

        return VersionTemplate.CreateLike(definedVersion, lastRelease.Version.GetNext(changes.Greatest));
    }

    // Such a merge has nothing of its own: git would merge the folder in the same way again. It brings commits that count by
    // themselves, or the release commit of a pull request.
    private static bool IsOnlyMerge(LibGit2Sharp.IRepository repository, Commit change, string folder)
    {
        // The report has read it from a repository that is closed already.
        var commit = repository.Lookup<Commit>(change.Id);

        return commit.Parents.ToList() switch
        {
            [_] or [] => false,
            var parents when parents.Any(HasSameFolder) => true,
            [var first, var second] => MergeAgain(first, second) is { } tree && tree[folder]?.Target.Id == commit[folder]?.Target.Id,
            _ => false,
        };

        bool HasSameFolder(Commit parent) => parent[folder]?.Target.Id == commit[folder]?.Target.Id;

        Tree? MergeAgain(Commit first, Commit second)
        {
            try
            {
                return repository.ObjectDatabase.MergeCommits(first, second, new MergeTreeOptions()) is { Status: MergeTreeStatus.Succeeded } merge
                    ? merge.Tree
                    : null;
            }
            catch (NotFoundException)
            {
                // A clone with a filter, such as 'blob:none', does not have all files, and only git itself can get them.
                return null;
            }
        }
    }

    // A release is known only by its tag. Until the merged release commit has one, its changes would be released again.
    private void CheckLastReleaseIsTagged(
        LibGit2Sharp.IRepository repository,
        IRecord record,
        IRelease? lastOfThisBranch,
        IReadOnlyList<(Commit Commit, string Tag)> releaseCommits,
        VersionTemplate? requestedVersion)
    {
        var tagPrefix = ReleasePreview.GetTagPrefix(record.GetHierarchicalName());
        var (commit, tag) = releaseCommits
            .FirstOrDefault(release => release.Tag.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)
                && VersionText.TryParse(release.Tag[tagPrefix.Length..], out var version)
                && (lastOfThisBranch is null || version.ComparePrecedenceTo(lastOfThisBranch.Version) > 0));

        if (commit is null)
        {
            return;
        }

        var existingTag = repository.Tags.FirstOrDefault(existing => existing.FriendlyName.EqualsOrdinalIgnoreCase(tag));

        if (requestedVersion is not null)
        {
            // The person has decided, but may not know it. The same version is refused later.
            if (existingTag is null && !tag.EqualsOrdinalIgnoreCase($"{tagPrefix}{requestedVersion.Version}"))
            {
                Output.WriteWarning($"The release {tag} has no tag yet (commit {commit.Sha[..7]}), so its changes can be in this release again. Create the tag with 'mrepo release tag {tag} --yes' first, when they should not be.");
            }

            return;
        }

        throw ReleaseStoppedException.WrongInput(existingTag is null
            ? $"The release {tag} has no tag yet (commit {commit.Sha[..7]}), so its changes could be released again. Create the tag with 'mrepo release tag {tag} --yes', or say another version with --version."
            : $"The release {tag} is in this branch (commit {commit.Sha[..7]}), but its tag is at commit {existingTag.PeeledTarget.Sha[..7]} of another one. A rebase or a squash does that. Only you know the next version, so say it with --version.");
    }

    private void EnsureNamesAreFree(
        LibGit2Sharp.IRepository repository,
        RemoteRefs? remoteRefs,
        ReleasePreview preview,
        ReleaseRequest request,
        IReadOnlyList<(Commit Commit, string Tag)> releaseCommits)
    {
        var (tag, branch, remote) = (preview.Tag, preview.Branch, request.Remote);

        if (!Reference.IsValidName($"refs/tags/{tag}"))
        {
            throw ReleaseStoppedException.WrongInput($"Git does not allow the name '{tag}' for a tag.");
        }

        if (ReleaseChecks.FindInTheWay(repository.Tags.Select(existing => existing.FriendlyName), tag) is { } localTag)
        {
            throw ReleaseStoppedException.WrongInput(CreateMessage("tag", tag, localTag, "in this clone"));
        }

        if (remoteRefs is not null && ReleaseChecks.FindInTheWay(remoteRefs.Tags.Keys, tag) is { } remoteTag)
        {
            throw ReleaseStoppedException.WrongInput(CreateMessage("tag", tag, remoteTag, $"on '{remote}'"));
        }

        var (earlierCommit, _) = releaseCommits.FirstOrDefault(release => release.Tag.EqualsOrdinalIgnoreCase(tag));

        if (earlierCommit is not null)
        {
            throw ReleaseStoppedException.WrongInput($"The release {tag} is already in this branch (commit {earlierCommit.Sha[..7]}), only its tag is missing. Create it with 'mrepo release tag {tag} --yes'.");
        }

        if (repository.Head.Tip[preview.NotesRepoPath] is not null
            || fileSystem.File.Exists(fileSystem.Path.Combine(RepositoryPath, preview.NotesRepoPath)))
        {
            throw ReleaseStoppedException.WrongInput($"The release notes '{preview.NotesRepoPath}' already exist, and they are not overwritten. Remove the file first.");
        }

        var (branches, place) = request.Publishing switch
        {
            ReleasePublishing.Branch => (repository.Branches.Where(existing => !existing.IsRemote).Select(existing => existing.FriendlyName), "in this clone"),
            ReleasePublishing.Pr => (remoteRefs!.Branches.Keys, $"on '{remote}'"),
            _ => ([], string.Empty),
        };

        if (ReleaseChecks.FindInTheWay(branches, branch) is { } existingBranch)
        {
            throw ReleaseStoppedException.WrongInput(CreateMessage("branch", branch, existingBranch, place));
        }

        static string CreateMessage(string kind, string name, string existingName, string place)
        {
            return name == existingName
                ? $"The {kind} '{name}' already exists {place}."
                : $"The {kind} '{name}' cannot be created, because '{existingName}' exists {place}.";
        }
    }

    private async Task<Signature> GetIdentityAsync(string variable)
    {
        try
        {
            return await git.GetIdentityAsync(RepositoryPath, variable);
        }
        catch (GitCommandException)
        {
            throw ReleaseStoppedException.WrongInput("Git does not know who makes the release commit. Set 'user.name' and 'user.email' with 'git config', or the variables GIT_AUTHOR_NAME, GIT_AUTHOR_EMAIL, GIT_COMMITTER_NAME and GIT_COMMITTER_EMAIL.");
        }
    }

    private async Task<string> FindGitHubRepositoryAsync(string remote)
    {
        try
        {
            return await gitHub.FindRepositoryAsync(RepositoryPath, (await git.GetPushUrlsAsync(RepositoryPath, remote))[0]);
        }
        catch (ProcessNotFoundException)
        {
            throw ReleaseStoppedException.WrongInput("A pull request needs the GitHub CLI, and 'gh' is not installed. Use another value for --publish, or install it.");
        }
        catch (GitCommandException exception)
        {
            // Gh knows an alias of SSH only in the remotes of a clone, and not in a URL.
            var advice = exception.Message.Contains("error connecting to", StringComparison.OrdinalIgnoreCase)
                ? "The server cannot be reached. The URL of the remote has to name the server itself, and not an alias of the SSH settings."
                : "Sign in with 'gh auth login', or set GH_TOKEN.";

            throw ReleaseStoppedException.WrongInput($"The GitHub CLI cannot open a pull request on '{remote}'. {advice}\n{exception.Message}");
        }
    }

    private byte[] CreateVersionFile(ReleasePreview preview)
    {
        try
        {
            return ReleaseHelper.CreateVersionFile(preview.VersionDefinition.Template, preview.VersionFileFullPath, fileSystem)
                ?? throw new JsonException("The file is empty.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw ReleaseStoppedException.WrongInput($"The file '{GetRepositoryPath(preview.VersionFileFullPath)}' cannot be read.\n{exception.Message}");
        }
    }

    private async Task PushAsync(LibGit2Sharp.IRepository repository, Commit commit, ReleasePreview preview, string branch, string remote)
    {
        // The hook 'pre-push' of the clone can take a while, and it can ask at the terminal.
        Output.WriteLine($"Pushing to '{remote}'...");

        try
        {
            await git.PushAsync(RepositoryPath, remote, (commit, $"refs/heads/{branch}"), (commit, $"refs/tags/{preview.Tag}"));
        }
        catch (OperationCanceledException)
        {
            throw ReleaseStoppedException.Aborted($"Stopped during the push, so the release can be on '{remote}' or not. Look if it has the tag '{preview.Tag}'. Nothing has changed in this clone.");
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput(exception.IsPushUncertain
                ? $"The push to '{remote}' failed, and the remote cannot be read now, so the release can be there or not. Look if it has the tag '{preview.Tag}'. Nothing has changed in this clone.\n{exception.Message}"
                : $"The push to '{remote}' failed, so nothing has been released, and nothing has changed in this clone. When the branch '{branch}' takes only pull requests, use '--publish pr'.\n{exception.Message}");
        }

        // The release is out, so nothing below is a failure any more.
        Output.WriteLine($"Released {preview.Tag} at commit {commit.Sha[..7]}.");
        CreateLocalTag(repository, preview.Tag, commit);

        try
        {
            await git.FastForwardAsync(RepositoryPath, commit);
        }
        catch (Exception exception) when (exception is GitCommandException or ProcessNotFoundException or OperationCanceledException)
        {
            Output.WriteLine($"The branch '{branch}' of this clone could not follow. Run 'git merge --ff-only {preview.Tag}'.");
            ShowDetails(exception.Message);
        }
    }

    private async Task CreateBranchAsync(LibGit2Sharp.IRepository repository, Commit commit, string branch)
    {
        try
        {
            await git.SwitchToNewBranchAsync(RepositoryPath, branch, commit);
        }
        catch (GitCommandException exception) when (IsReady())
        {
            // Only a hook has failed, and git runs it after the switch.
            ShowDetails(exception.Message);
        }
        catch (OperationCanceledException) when (!IsReady())
        {
            throw ReleaseStoppedException.Aborted($"Stopped before the branch {branch} was ready. Look at 'git status'.");
        }
        catch (OperationCanceledException)
        {
            // It was too late.
        }

        Output.WriteLine($"The branch {branch} is ready and checked out. Nothing has been pushed.");

        bool IsReady() => repository.Head.FriendlyName == branch && repository.Head.Tip == commit;
    }

    private async Task OpenPullRequestAsync(Commit commit, ReleasePreview preview, string branch, string remote, string gitHubRepository)
    {
        Output.WriteLine($"Pushing to '{remote}'...");

        try
        {
            await git.PushAsync(RepositoryPath, remote, (commit, $"refs/heads/{preview.Branch}"));
        }
        catch (OperationCanceledException)
        {
            throw ReleaseStoppedException.Aborted($"Stopped during the push, so the branch '{preview.Branch}' can be on '{remote}' or not. There is no pull request. Delete the branch before the next try: git push {remote} --delete {preview.Branch}");
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput(exception.IsPushUncertain
                ? $"The push of '{preview.Branch}' to '{remote}' failed, and the remote cannot be read now, so the branch can be there or not. There is no pull request. Delete the branch before the next try: git push {remote} --delete {preview.Branch}\n{exception.Message}"
                : $"The push of '{preview.Branch}' to '{remote}' failed, so there is no pull request.\n{exception.Message}");
        }

        var message = ReleaseCommit.CreateMessage(preview.Tag);

        // Without the notes: they can be longer than GitHub allows, and a text such as '@types/node' would notify somebody.
        var body = $"""
            Releases `{preview.Tag}`. The release notes are in `{preview.NotesRepoPath}` of this pull request.

            The merge is the release. Merge it before other changes of {preview.ItemName}, because its notes would not have them. Keep the message of the commit, `{message}`, because the tag is created from it:

            ```bash
            mrepo release tag {preview.Tag} --yes
            ```
            """;

        try
        {
            var address = await gitHub.CreatePullRequestAsync(RepositoryPath, new PullRequest(gitHubRepository, branch, preview.Branch, message, body));
            Output.WriteLine($"The pull request is open: {address}");
            Output.WriteLine($"Its merge is the release. Then run: mrepo release tag {preview.Tag} --yes");
        }
        catch (OperationCanceledException)
        {
            throw ReleaseStoppedException.Aborted($"Stopped. The branch '{preview.Branch}' is on '{remote}', and its pull request can be open or not.");
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput($"The branch '{preview.Branch}' is on '{remote}', but the pull request is not open. Open it by hand, or delete the branch before the next try: git push {remote} --delete {preview.Branch}\n{exception.Message}");
        }
    }

    private void ShowRelease(ReleasePreview preview, IItem item, string branch, ReleaseRequest request)
    {
        var changes = preview.Changes;
        var versionFile = GetRepositoryPath(preview.VersionFileFullPath);

        Output.WriteLine($"Release of {item.Record.GetTypeAsString().ToLowerInvariant()} {preview.ItemName}");
        Output.WriteLine($"  Branch:        {branch}");
        Output.WriteLine($"  Last release:  {preview.PreviousRelease?.Version.ToString() ?? "none"}");
        Output.WriteLine($"  Changes:       {changes.Major.Count} major, {changes.Minor.Count} minor, {changes.Patch.Count} patch, {changes.Harmless.Count} harmless, {changes.Unknown.Count} unknown");
        Output.WriteLine($"  Version:       {preview.VersionDefinition.Version}");
        Output.WriteLine($"  Version file:  {versionFile} ({(preview.IsVersionFileOutdated ? $"{preview.DefinedVersionText} -> {preview.VersionDefinition.Template}" : "not changed")})");
        Output.WriteLine($"  Notes:         {preview.NotesRepoPath}");
        Output.WriteLine($"  Tag:           {preview.Tag}");
        Output.WriteLine($"  Publish:       {DescribePublishing()}");
        Output.WriteLine();

        string DescribePublishing() => request.Publishing switch
        {
            ReleasePublishing.Push => $"push the commit and the tag to {branch} on {request.Remote}",
            ReleasePublishing.Pr => $"open a pull request from {preview.Branch} to {branch} on {request.Remote}",
            _ => $"create the local branch {preview.Branch}",
        };
    }

    private void ShowNotes(string notes)
    {
        foreach (var line in notes.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
        {
            Output.WriteLine(line);
        }

        Output.WriteLine();
    }

    private string GetRepositoryPath(string fullPath)
    {
        return fullPath.GetRelativePath(RepositoryPath);
    }

    private static string CreateList(IReadOnlyList<string> names)
    {
        const int maxCount = 10;
        var lines = names.Take(maxCount).Select(name => $"- {name}");
        return string.Join('\n', names.Count > maxCount ? lines.Append($"- and {names.Count - maxCount} more") : lines);
    }
}
