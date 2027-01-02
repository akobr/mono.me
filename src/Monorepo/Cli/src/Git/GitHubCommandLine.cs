using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Processes;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// The installed gh, with the sign-in of the user or the token of the variable GH_TOKEN. It never asks.
/// </summary>
public sealed class GitHubCommandLine(IProcessRunner processRunner)
{
    private static readonly Dictionary<string, string> _environment = new()
    {
        ["GH_PROMPT_DISABLED"] = "1",
        ["GH_NO_UPDATE_NOTIFIER"] = "1",
        ["NO_COLOR"] = "1",
    };

    /// <summary>
    /// Finds the repository on GitHub. This also proves that gh is signed in and sees it.
    /// </summary>
    /// <param name="repositoryPath">The root of the local repository.</param>
    /// <param name="remoteUrl">The URL of the remote, in any form that git takes, but without an alias of the SSH settings.</param>
    /// <returns>The address of the repository, such as https://github.com/akobr/mono.me.</returns>
    /// <exception cref="GitCommandException">It is not there, or gh may not read it.</exception>
    public Task<string> FindRepositoryAsync(string repositoryPath, string remoteUrl)
    {
        return RunAsync(repositoryPath, "repo", "view", remoteUrl, "--json", "url", "--jq", ".url");
    }

    /// <summary>
    /// Opens a pull request of a branch that is already pushed.
    /// </summary>
    /// <returns>The address of the pull request.</returns>
    /// <exception cref="GitCommandException">It is not open.</exception>
    public async Task<string> CreatePullRequestAsync(string repositoryPath, PullRequest pullRequest)
    {
        var output = await RunAsync(
            repositoryPath,
            "pr",
            "create",
            "--repo",
            pullRequest.Repository,
            "--base",
            pullRequest.Base,
            "--head",
            pullRequest.Head,
            "--title",
            pullRequest.Title,
            "--body",
            pullRequest.Body);

        return output.Split('\n').Last();
    }

    private async Task<string> RunAsync(string repositoryPath, params string[] arguments)
    {
        var result = await processRunner.RunAsync("gh", arguments, repositoryPath, _environment);

        return result.IsSuccess
            ? result.Output.Trim()
            : throw new GitCommandException($"gh {arguments[0]} {arguments[1]}", result.Error);
    }
}
