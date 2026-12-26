using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Ranges;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// The variables and the payload of a workflow run of GitHub Actions.
/// </summary>
internal sealed class GitHubRun : IProcessEnvironment
{
    private const string PAYLOAD_PATH = "/github/event.json";

    private readonly Dictionary<string, string> _variables;
    private readonly MockFileSystem _fileSystem = new();

    private GitHubRun(string eventName, string commit, object payload)
    {
        _variables = new Dictionary<string, string>
        {
            ["GITHUB_ACTIONS"] = "true",
            ["GITHUB_EVENT_NAME"] = eventName,
            ["GITHUB_EVENT_PATH"] = PAYLOAD_PATH,
            ["GITHUB_SHA"] = commit,
        };

        _fileSystem.AddFile(PAYLOAD_PATH, new MockFileData(JsonSerializer.Serialize(payload)));
    }

    public static GitHubRun PullRequest(string commit, string source, string target)
    {
        return new GitHubRun("pull_request", commit, new { pull_request = new { head = new { @ref = source }, @base = new { @ref = target, sha = new string('1', 40) } } });
    }

    public static GitHubRun Push(string before, string after, string reference = "refs/heads/main", bool deleted = false)
    {
        return new GitHubRun("push", after, new { @ref = reference, before, after, deleted, repository = new { default_branch = "main" } });
    }

    public static GitHubRun Other(string eventName, string commit)
    {
        return new GitHubRun(eventName, commit, new { });
    }

    public string? GetVariable(string name)
    {
        return _variables.GetValueOrDefault(name);
    }

    public GitHubActionsContextProvider CreateProvider()
    {
        return new GitHubActionsContextProvider(_fileSystem, this);
    }
}
