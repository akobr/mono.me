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
    GitHubCommandLine gitHub)
    : UnattendedOperation(output)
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
        var preview = await CreatePreviewAsync(repository, item, versionFilePath, request.Version);
        EnsureNamesAreFree(repository, remoteRefs, preview, request);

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
                await git.SwitchToNewBranchAsync(RepositoryPath, preview.Branch, commit);
                Output.WriteLine($"The branch {preview.Branch} is ready and checked out. Nothing has been pushed.");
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

        if (repository.Head.Tip[path] is null)
        {
            throw ReleaseStoppedException.WrongInput($"The file '{path}' is not in the last commit. Commit it first. The letter case of the folder counts too.");
        }

        if (repository.RetrieveStatus(path) is not FileStatus.Unaltered)
        {
            throw ReleaseStoppedException.WrongInput($"The file '{path}' has changes without a commit. Commit or restore it first.");
        }
    }

    /// <returns>The refs of the remote, or null when there is none and nothing would be pushed.</returns>
    private async Task<RemoteRefs?> ReadRemoteAsync(LibGit2Sharp.IRepository repository, ReleaseRequest request, string branch, string itemName)
    {
        if (request.Publishing is ReleasePublishing.Branch && repository.Network.Remotes[request.Remote] is null)
        {
            return null;
        }

        var remote = request.Remote;
        var (refs, tip) = await ReleaseChecks.ReadRemoteAsync(repository, git, RepositoryPath, remote, branch);

        if (tip != repository.Head.Tip.Sha)
        {
            var isOnlyAhead = repository.Lookup<Commit>(tip) is { } remoteCommit
                && repository.ObjectDatabase.FindMergeBase(remoteCommit, repository.Head.Tip) == remoteCommit;

            throw ReleaseStoppedException.WrongInput(isOnlyAhead
                ? $"The branch '{branch}' has commits that are not on '{remote}'. Push them first."
                : $"The branch '{branch}' is not at the same commit as on '{remote}', so changes would be missing in the release. Run 'git pull --tags {remote} {branch}' first.");
        }

        var tagPrefix = ReleasePreview.GetTagPrefix(itemName);
        var localTags = repository.Tags.Select(tag => tag.FriendlyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingTags = refs.Tags.Keys
            .Where(tag => tag.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)
                && VersionText.TryParse(tag[tagPrefix.Length..], out _)
                && !localTags.Contains(tag))
            .ToList();

        return missingTags.Count < 1
            ? refs
            : throw ReleaseStoppedException.WrongInput($"The clone does not have all tags of '{remote}', so the last release would be a wrong one. Run 'git fetch --tags {remote}' first. Missing:\n{CreateList(missingTags)}");
    }

    private async Task<ReleasePreview> CreatePreviewAsync(LibGit2Sharp.IRepository repository, IItem item, string versionFilePath, VersionTemplate? requestedVersion)
    {
        var allReleases = await item.GetAllReleasesAsync();
        var lastOfThisBranch = ReleaseHistory.GetReleasesOfThisBranch(repository, allReleases) is [var last, ..] ? last : null;
        var basis = history.Read(repository, allReleases, item.Record.RepoRelativePath);
        var definedVersion = await item.TryGetDefinedVersionAsync();
        var version = requestedVersion ?? CalculateVersion(repository, item.Record, basis, lastOfThisBranch, definedVersion);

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
    private static VersionTemplate CalculateVersion(
        LibGit2Sharp.IRepository repository,
        IRecord record,
        ReleaseBasis basis,
        IRelease? lastOfThisBranch,
        IVersionTemplate? definedVersion)
    {
        var (folder, changes) = (record.RepoRelativePath, basis.Changes);
        EnsureLastReleaseIsTagged(repository, record, basis.LastRelease);

        if (basis.LastRelease is not { } lastRelease)
        {
            throw ReleaseStoppedException.WrongInput($"'{folder}' has no release yet. Say its first version, for example: --version {definedVersion?.Template ?? Constants.DEFAULT_INITIAL_VERSION}");
        }

        if (lastRelease != lastOfThisBranch)
        {
            throw ReleaseStoppedException.WrongInput($"The last release {lastRelease.Version} is not in the history of this branch, so the next version cannot be calculated. Say it with --version.");
        }

        if (changes.IsEmpty)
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

    // A release is known only by its tag. Until the merged release commit has one, its changes would be released again.
    private static void EnsureLastReleaseIsTagged(LibGit2Sharp.IRepository repository, IRecord record, IRelease? lastRelease)
    {
        var tagPrefix = ReleasePreview.GetTagPrefix(record.GetHierarchicalName());
        var (commit, tag) = repository
            .GetReleaseCommits(repository.Head.Tip)
            .FirstOrDefault(release => release.Tag.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)
                && VersionText.TryParse(release.Tag[tagPrefix.Length..], out var version)
                && (lastRelease is null || version.ComparePrecedenceTo(lastRelease.Version) > 0));

        if (commit is not null)
        {
            throw ReleaseStoppedException.WrongInput($"The release {tag} has no tag yet (commit {commit.Sha[..7]}), so its changes would be released again. Create the tag with 'mrepo release tag {tag} --yes', or say another version with --version.");
        }
    }

    private void EnsureNamesAreFree(LibGit2Sharp.IRepository repository, RemoteRefs? remoteRefs, ReleasePreview preview, ReleaseRequest request)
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

        var (earlierCommit, _) = repository
            .GetReleaseCommits(repository.Head.Tip)
            .FirstOrDefault(release => release.Tag.EqualsOrdinalIgnoreCase(tag));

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
            return await gitHub.FindRepositoryAsync(RepositoryPath, await git.GetPushUrlAsync(RepositoryPath, remote));
        }
        catch (ProcessNotFoundException)
        {
            throw ReleaseStoppedException.WrongInput("A pull request needs the GitHub CLI, and 'gh' is not installed. Use another value for --publish, or install it.");
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput($"The GitHub CLI cannot open a pull request on '{remote}'. Sign in with 'gh auth login', or set GH_TOKEN.\n{exception.Message}");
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
        try
        {
            await git.PushAsync(RepositoryPath, remote, (commit, $"refs/heads/{branch}"), (commit, $"refs/tags/{preview.Tag}"));
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput($"The push to '{remote}' failed, so nothing has been released, and nothing has changed in this clone. When the branch '{branch}' takes only pull requests, use '--publish pr'.\n{exception.Message}");
        }

        repository.Tags.Add(preview.Tag, commit);
        Output.WriteLine($"Released {preview.Tag} at commit {commit.Sha[..7]}.");

        try
        {
            await git.FastForwardAsync(RepositoryPath, commit);
        }
        catch (GitCommandException exception)
        {
            // The release is out, so this is no failure any more.
            Output.WriteLine($"The branch '{branch}' of this clone could not follow. Run 'git pull {remote} {branch}'.");

            foreach (var line in exception.Message.Split('\n'))
            {
                Output.WriteLine($"  {line}");
            }
        }
    }

    private async Task OpenPullRequestAsync(Commit commit, ReleasePreview preview, string branch, string remote, string gitHubRepository)
    {
        try
        {
            await git.PushAsync(RepositoryPath, remote, (commit, $"refs/heads/{preview.Branch}"));
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput($"The push of '{preview.Branch}' to '{remote}' failed, so there is no pull request.\n{exception.Message}");
        }

        var message = ReleaseCommit.CreateMessage(preview.Tag);

        // Without the notes: they can be longer than GitHub allows, and a text such as '@types/node' would notify somebody.
        var body = $"""
            Releases `{preview.Tag}`. The release notes are in `{preview.NotesRepoPath}` of this pull request.

            The merge is the release. Keep the message of the commit, `{message}`, because the tag is created from it:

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
