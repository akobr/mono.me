using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Processes;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// The installed git. It knows the credentials of the user, which LibGit2Sharp does not: credential helpers, SSH keys, and the
/// token of a CI/CD job. It never asks for them.
/// </summary>
public sealed partial class GitCommandLine(IProcessRunner processRunner)
{
    // The last helper, so git asks it only when nothing else has an answer. It is silent without gh.
    private const string GITHUB_CREDENTIAL_HELPER =
        "credential.helper=!f() { command -v gh >/dev/null 2>&1 && gh auth git-credential \"$@\"; }; f";

    private static readonly Dictionary<string, string> _environment = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GCM_INTERACTIVE"] = "never",

        // The messages are shown next to the English ones of this tool.
        ["LC_ALL"] = "C.UTF-8",
    };

    [GeneratedRegex(@"(?<=://)[^/@\s]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentialsRegex { get; }

    [GeneratedRegex(@"\A(?<name>.*) <(?<email>[^<>]*)> (?<time>\d+) (?<sign>[+-])(?<hours>\d\d)(?<minutes>\d\d)\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdentityRegex { get; }

    /// <summary>
    /// Reads the branches and the tags of a remote.
    /// </summary>
    /// <exception cref="GitCommandException">The remote cannot be read.</exception>
    public async Task<RemoteRefs> ReadRemoteRefsAsync(string repositoryPath, string remote)
    {
        return RemoteRefs.Parse(await RunWithCredentialsAsync(repositoryPath, "ls-remote", "--heads", "--tags", remote));
    }

    /// <summary>
    /// Pushes all refs or none.
    /// </summary>
    /// <param name="repositoryPath">The root of the repository.</param>
    /// <param name="remote">The name of the remote.</param>
    /// <param name="refs">The commits with the full names of their refs on the remote.</param>
    /// <exception cref="GitCommandException">Nothing was pushed.</exception>
    public Task PushAsync(string repositoryPath, string remote, params (Commit Commit, string Ref)[] refs)
    {
        return RunWithCredentialsAsync(
            repositoryPath,
            ["push", "--atomic", "--no-follow-tags", remote, .. refs.Select(item => $"{item.Commit.Sha}:{item.Ref}")]);
    }

    /// <summary>
    /// Gets the URL that the remote is pushed to, without a user and a password.
    /// </summary>
    /// <exception cref="GitCommandException">There is no such remote.</exception>
    public async Task<string> GetPushUrlAsync(string repositoryPath, string remote)
    {
        return HideCredentials((await RunAsync(repositoryPath, "remote", "get-url", "--push", remote)).Trim());
    }

    /// <summary>
    /// Gets the author or the committer from the settings and the environment variables, as git uses them for a commit.
    /// </summary>
    /// <param name="repositoryPath">The root of the repository.</param>
    /// <param name="variable">GIT_AUTHOR_IDENT or GIT_COMMITTER_IDENT.</param>
    /// <exception cref="GitCommandException">The name or the e-mail is missing. Git does not guess them here.</exception>
    public async Task<Signature> GetIdentityAsync(string repositoryPath, string variable)
    {
        var identity = await RunAsync(repositoryPath, "-c", "user.useConfigOnly=true", "var", variable);
        var match = IdentityRegex.Match(identity.Trim());

        if (!match.Success)
        {
            throw new GitCommandException($"git var {variable}", "The identity cannot be read.");
        }

        var offset = new TimeSpan(Parse("hours"), Parse("minutes"), 0);
        var time = DateTimeOffset.FromUnixTimeSeconds(long.Parse(match.Groups["time"].ValueSpan, CultureInfo.InvariantCulture));

        return new Signature(
            match.Groups["name"].Value,
            match.Groups["email"].Value,
            time.ToOffset(match.Groups["sign"].Value is "-" ? -offset : offset));

        int Parse(string group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Moves the current branch forward to a commit. Files with other changes stay as they are.
    /// </summary>
    /// <exception cref="GitCommandException">Nothing has changed.</exception>
    public Task FastForwardAsync(string repositoryPath, Commit commit)
    {
        return RunAsync(repositoryPath, "merge", "--ff-only", commit.Sha);
    }

    /// <summary>
    /// Creates a branch and switches to it. Files with other changes stay as they are.
    /// </summary>
    /// <exception cref="GitCommandException">Nothing has changed.</exception>
    public Task SwitchToNewBranchAsync(string repositoryPath, string branch, Commit commit)
    {
        return RunAsync(repositoryPath, "switch", "--no-track", "--create", branch, commit.Sha);
    }

    internal static string HideCredentials(string text)
    {
        return UrlCredentialsRegex.Replace(text, string.Empty);
    }

    private Task<string> RunWithCredentialsAsync(string repositoryPath, params string[] arguments)
    {
        return RunAsync(repositoryPath, ["-c", "core.askPass=", "-c", GITHUB_CREDENTIAL_HELPER, .. arguments]);
    }

    private async Task<string> RunAsync(string repositoryPath, params string[] arguments)
    {
        var result = await processRunner.RunAsync("git", arguments, repositoryPath, _environment);

        return result.IsSuccess
            ? result.Output
            : throw new GitCommandException($"git {string.Join(' ', arguments)}", result.Error);
    }
}
