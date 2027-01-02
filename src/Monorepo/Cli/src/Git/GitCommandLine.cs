using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// The installed git. It knows the credentials of the user, which LibGit2Sharp does not: credential helpers, SSH keys, and the
/// token of a CI/CD job. It never asks for them.
/// </summary>
public sealed partial class GitCommandLine(IProcessRunner processRunner, IProcessEnvironment processEnvironment)
{
    private const string CALL_GH = "command -v gh >/dev/null 2>&1 && gh auth git-credential \"$@\"";

    private static readonly Dictionary<string, string> _environment = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GCM_INTERACTIVE"] = "never",

        // The messages are shown next to the English ones of this tool, and some of them are read.
        ["LC_ALL"] = "C.UTF-8",
        ["LANGUAGE"] = string.Empty,
    };

    private Dictionary<string, string>? _environmentForRemotes;

    [GeneratedRegex(@"(?<=://)[^/@\s]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentialsRegex { get; }

    // No helper has an answer, and nobody can be asked.
    [GeneratedRegex(@"could not read (Username|Password) for", RegexOptions.CultureInvariant)]
    private static partial Regex NoCredentialsRegex { get; }

    [GeneratedRegex(@"Authentication failed for", RegexOptions.CultureInvariant)]
    private static partial Regex WrongCredentialsRegex { get; }

    [GeneratedRegex(@"\A[A-Za-z0-9.-]+(:\d+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex HostRegex { get; }

    // The program at the start of a command line for a shell.
    [GeneratedRegex("""\A\s*(?:"(?<program>[^"]+)"|'(?<program>[^']+)'|(?<program>\S+))""", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramRegex { get; }

    [GeneratedRegex(@"\A(?<name>.*) <(?<email>[^<>]*)> (?<time>\d+) (?<sign>[+-])(?<hours>\d\d)(?<minutes>\d\d)\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdentityRegex { get; }

    /// <summary>
    /// Reads the branches and the tags of a remote.
    /// </summary>
    /// <exception cref="GitCommandException">The remote cannot be read.</exception>
    public async Task<RemoteRefs> ReadRemoteRefsAsync(string repositoryPath, string remote)
    {
        return RemoteRefs.Parse(await RunOnRemoteAsync(repositoryPath, "ls-remote", "--heads", "--tags", remote));
    }

    /// <summary>
    /// Reads the branches and the tags of the repository that the remote is pushed to. It can be another one than the remote is
    /// fetched from, such as a fork.
    /// </summary>
    /// <exception cref="GitCommandException">The remote cannot be read.</exception>
    public async Task<RemoteRefs> ReadPushedRefsAsync(string repositoryPath, string remote)
    {
        return await ReadRemoteRefsAsync(repositoryPath, await GetPushedRepositoryAsync(repositoryPath, remote));
    }

    /// <summary>
    /// Gets the commits of a branch from the repository that the remote is pushed to. No branch and no tag of the clone changes.
    /// </summary>
    /// <exception cref="GitCommandException">The remote cannot be read.</exception>
    public async Task FetchPushedCommitsAsync(string repositoryPath, string remote, string branch)
    {
        var repository = await GetPushedRepositoryAsync(repositoryPath, remote);
        await RunOnRemoteAsync(repositoryPath, "fetch", "--no-tags", "--no-write-fetch-head", "--refmap=", repository, $"refs/heads/{branch}");
    }

    /// <summary>
    /// Pushes all refs or none. The connection can break after the remote has taken them, so a failure is checked there.
    /// </summary>
    /// <param name="repositoryPath">The root of the repository.</param>
    /// <param name="remote">The name of the remote.</param>
    /// <param name="refs">The commits or tags with the full names of their refs on the remote.</param>
    /// <exception cref="GitCommandException">Nothing was pushed, or nobody knows it.</exception>
    public async Task PushAsync(string repositoryPath, string remote, params (GitObject Object, string Ref)[] refs)
    {
        string[] arguments = ["push", "--atomic", "--no-follow-tags", remote, .. refs.Select(item => $"{item.Object.Sha}:{item.Ref}")];

        try
        {
            await RunOnRemoteAsync(repositoryPath, arguments);
        }
        catch (GitCommandException pushException)
        {
            RemoteRefs remoteRefs;

            try
            {
                remoteRefs = await ReadPushedRefsAsync(repositoryPath, remote);
            }
            catch (GitCommandException)
            {
                throw new GitCommandException(string.Join(' ', arguments), pushException.Message) { IsPushUncertain = true };
            }

            if (!refs.All(item => remoteRefs.Find(item.Ref) == item.Object.Peel<Commit>().Sha))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Gets the URLs that the remote is pushed to, without a user and a password. Mostly it is one.
    /// </summary>
    /// <exception cref="GitCommandException">There is no such remote.</exception>
    public async Task<IReadOnlyList<string>> GetPushUrlsAsync(string repositoryPath, string remote)
    {
        return HideCredentials(await RunAsync(repositoryPath, "remote", "get-url", "--push", "--all", remote))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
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
    /// <exception cref="GitCommandException">Nothing has changed, or a hook has failed after the switch.</exception>
    public Task SwitchToNewBranchAsync(string repositoryPath, string branch, Commit commit)
    {
        return RunAsync(repositoryPath, "switch", "--no-track", "--create", branch, commit.Sha);
    }

    internal static string HideCredentials(string text)
    {
        return UrlCredentialsRegex.Replace(text, string.Empty);
    }

    /// <summary>
    /// Gets the name of the remote, or its URL for a push when that is another one.
    /// </summary>
    private async Task<string> GetPushedRepositoryAsync(string repositoryPath, string remote)
    {
        var fetchUrl = (await RunAsync(repositoryPath, "remote", "get-url", remote)).Trim();
        var pushUrl = (await RunAsync(repositoryPath, "remote", "get-url", "--push", remote)).Trim();

        return pushUrl == fetchUrl ? remote : pushUrl;
    }

    /// <summary>
    /// Runs a command that talks to the remote. When git has no credentials, or wrong ones, it is run again with the ones of gh.
    /// </summary>
    private async Task<string> RunOnRemoteAsync(string repositoryPath, params string[] arguments)
    {
        _environmentForRemotes ??= await CreateEnvironmentForRemotesAsync(repositoryPath);
        var result = await processRunner.RunAsync("git", arguments, repositoryPath, _environmentForRemotes);

        if (!result.IsSuccess && (NoCredentialsRegex.IsMatch(result.Error) || WrongCredentialsRegex.IsMatch(result.Error)))
        {
            var secondResult = await processRunner.RunAsync("git", [.. CreateOptionsForGitHub(), .. arguments], repositoryPath, _environmentForRemotes);

            // When gh has no answer either, the first message says more.
            if (secondResult.IsSuccess || !NoCredentialsRegex.IsMatch(secondResult.Error))
            {
                result = secondResult;
            }
        }

        return GetOutput(result, arguments);
    }

    private async Task<string> RunAsync(string repositoryPath, params string[] arguments)
    {
        return GetOutput(await processRunner.RunAsync("git", arguments, repositoryPath, _environment), arguments);
    }

    private static string GetOutput(ProcessResult result, string[] arguments)
    {
        // The hook 'pre-push' can write its reason to the normal output.
        return result.IsSuccess
            ? result.Output
            : throw new GitCommandException(HideCredentials($"git {string.Join(' ', arguments)}"), $"{result.Output}\n{result.Error}");
    }

    /// <summary>
    /// Creates the options that make gh the only credential helper. Together with the helpers of the user it would not be enough
    /// to read the token: git gives the credentials that have worked to all helpers, and most of them save them.
    /// </summary>
    private IEnumerable<string> CreateOptionsForGitHub()
    {
        // The empty value removes the helpers before it.
        yield return "-c";
        yield return "credential.helper=";

        // gh would answer with the token for an enterprise server to any other server too.
        yield return "-c";
        yield return $"credential.helper=!f() {{ unset GH_ENTERPRISE_TOKEN GITHUB_ENTERPRISE_TOKEN; {CALL_GH}; }}; f";

        if (processEnvironment.GetVariable("GH_HOST") is { } host && HostRegex.IsMatch(host))
        {
            yield return "-c";
            yield return $"credential.https://{host}.helper=!f() {{ {CALL_GH}; }}; f";
        }
    }

    /// <summary>
    /// Creates the variables that stop git, and the programs it starts, from asking: a question would block a pipeline for ever.
    /// </summary>
    private async Task<Dictionary<string, string>> CreateEnvironmentForRemotesAsync(string repositoryPath)
    {
        var environment = new Dictionary<string, string>(_environment);

        // A pipeline can give its credentials with this program. The one of an editor opens a window, and so do the ones that git
        // takes from other places when the variable is missing.
        if (string.IsNullOrEmpty(processEnvironment.GetVariable("GIT_ASKPASS")) || processEnvironment.GetVariable("VSCODE_GIT_ASKPASS_MAIN") is not null)
        {
            environment["GIT_ASKPASS"] = string.Empty;
        }

        if (await FindOpenSshAsync(repositoryPath) is { } sshCommand)
        {
            environment["GIT_SSH_COMMAND"] = $"{sshCommand} -o BatchMode=yes";
        }

        return environment;
    }

    /// <summary>
    /// Finds the command for SSH in the places where git looks, in the same order.
    /// </summary>
    /// <returns>The command, or null when it is another program than OpenSSH, whose options are not known.</returns>
    private async Task<string?> FindOpenSshAsync(string repositoryPath)
    {
        var command = processEnvironment.GetVariable("GIT_SSH_COMMAND");

        if (string.IsNullOrWhiteSpace(command))
        {
            // It ends with 1 when the setting is missing.
            command = (await processRunner.RunAsync("git", ["config", "--get", "core.sshCommand"], repositoryPath, _environment)).Output.Trim();
        }

        if (!string.IsNullOrWhiteSpace(command))
        {
            return IsOpenSsh(ProgramRegex.Match(command).Groups["program"].Value) ? command : null;
        }

        // This one is a path and not a command for a shell.
        var path = processEnvironment.GetVariable("GIT_SSH");

        if (string.IsNullOrEmpty(path))
        {
            return "ssh";
        }

        return IsOpenSsh(path) ? $"'{path.Replace("'", "'\\''", StringComparison.Ordinal)}'" : null;

        static bool IsOpenSsh(string program)
        {
            return program.Split('/', '\\')[^1].ToLowerInvariant() is "ssh" or "ssh.exe";
        }
    }
}
