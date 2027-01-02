using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Triggers.Ranges;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The checks that a release and its tag share.
/// </summary>
internal static class ReleaseChecks
{
    public const string SHALLOW_MESSAGE = "The clone has only a part of the history, so the last release cannot be found. Fetch all of it: 'fetch-depth: 0' of actions/checkout, or 'git fetch --unshallow --tags'.";

    /// <summary>
    /// Gets the name of the current branch, when it is one to release from and its history is complete.
    /// </summary>
    public static string GetReleaseBranch(IRepository repository, ReleaseHistory history)
    {
        if (repository.Info.IsHeadDetached)
        {
            throw ReleaseStoppedException.WrongPlace("No branch is checked out (HEAD is detached), so there is nowhere to release to. Check out the branch, not only its commit.");
        }

        if (repository.Head.Tip is null)
        {
            throw ReleaseStoppedException.WrongInput("The repository has no commit yet.");
        }

        var branch = repository.Head.FriendlyName;

        if (!history.IsOnReleaseBranch(repository))
        {
            throw ReleaseStoppedException.WrongPlace($"The branch '{branch}' is not one to release from. They are in 'release.branches' of {Constants.MONOREPO_CONFIG_JSON}.");
        }

        if (repository.IsShallow())
        {
            throw ReleaseStoppedException.WrongInput(SHALLOW_MESSAGE);
        }

        return branch;
    }

    /// <summary>
    /// Reads the remote, which has to have the branch.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="git">The installed git.</param>
    /// <param name="repositoryPath">The root of the repository.</param>
    /// <param name="remote">The name of the remote.</param>
    /// <param name="branch">The branch on the remote.</param>
    /// <param name="isForPush">Read the repository that the remote is pushed to.</param>
    /// <returns>The refs, and the id of the last commit of the branch.</returns>
    public static async Task<(RemoteRefs Refs, string Tip)> ReadRemoteAsync(
        IRepository repository, GitCommandLine git, string repositoryPath, string remote, string branch, bool isForPush)
    {
        if (!HasRemote(repository, remote))
        {
            // The value can be a URL with a password.
            throw ReleaseStoppedException.WrongInput($"There is no remote '{GitCommandLine.HideCredentials(remote)}'. Use --remote with one of 'git remote'.");
        }

        if (isForPush)
        {
            await EnsureHasOnePushUrlAsync(git, repositoryPath, remote);
        }

        RemoteRefs refs;

        try
        {
            refs = await (isForPush ? git.ReadPushedRefsAsync(repositoryPath, remote) : git.ReadRemoteRefsAsync(repositoryPath, remote));
        }
        catch (GitCommandException exception)
        {
            throw ReleaseStoppedException.WrongInput($"The remote '{remote}' cannot be read.\n{exception.Message}");
        }

        return refs.Branches.TryGetValue(branch, out var tip)
            ? (refs, tip)
            : throw ReleaseStoppedException.WrongInput($"The remote '{remote}' has no branch '{branch}'. Push it first.");
    }

    /// <summary>
    /// Determines whether the clone has the remote. LibGit2Sharp cannot be asked for it by a text that is no valid name.
    /// </summary>
    public static bool HasRemote(IRepository repository, string remote)
    {
        return repository.Network.Remotes.Any(existing => existing.Name == remote);
    }

    /// <summary>
    /// Finds the name that stops git from creating a branch or a tag: the same one, or one above or below it. Git keeps
    /// 'release/v.1.0.0' as a file in the folder 'release', so there can be no 'release'.
    /// </summary>
    public static string? FindInTheWay(IEnumerable<string> existingNames, string newName)
    {
        // The case of the letters is ignored, because on Windows and macOS it is the same file.
        return existingNames.FirstOrDefault(name => IsSameOrAbove(name, newName) || IsSameOrAbove(newName, name));

        static bool IsSameOrAbove(string upper, string lower)
        {
            return $"{lower}/".StartsWith($"{upper}/", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Ensures that the remote is one repository. With more of them, git pushes to one after another, and the first ones would have
    /// the release when a later one refuses it.
    /// </summary>
    private static async Task EnsureHasOnePushUrlAsync(GitCommandLine git, string repositoryPath, string remote)
    {
        var urls = await git.GetPushUrlsAsync(repositoryPath, remote);

        if (urls.Count > 1)
        {
            throw ReleaseStoppedException.WrongInput($"The remote '{remote}' is pushed to {urls.Count} repositories, so a release could end in only some of them. Use --remote with a remote that has one URL.");
        }
    }
}
