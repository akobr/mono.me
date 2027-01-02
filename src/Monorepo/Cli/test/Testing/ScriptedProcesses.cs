using _42.Monorepo.Cli.Processes;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// Starts the real git, and answers instead of gh.
/// </summary>
internal sealed class ScriptedProcesses : IProcessRunner
{
    public const string PULL_REQUEST = "https://github.com/demo/shop/pull/7";

    private readonly ProcessRunner _runner;

    /// <param name="stopping">Says that the tool was stopped with Ctrl+C.</param>
    public ScriptedProcesses(CancellationToken stopping)
    {
        _runner = ProcessRunners.Create(stopping);
    }

    /// <summary>
    /// Gets the calls of all programs, each with its arguments in one line.
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <summary>
    /// Gets the arguments of the last call of 'gh pr create'.
    /// </summary>
    public IReadOnlyList<string> PullRequestArguments { get; private set; } = [];

    /// <summary>
    /// Gets or sets what happens on the remote in the meantime, just before the push.
    /// </summary>
    public Action BeforePush { get; set; } = () => { };

    public ProcessResult RepositoryAnswer { get; set; } = new(0, "https://github.com/demo/shop\n", string.Empty);

    public ProcessResult PullRequestAnswer { get; set; } = new(0, $"{PULL_REQUEST}\n", string.Empty);

    public bool IsGitHubInstalled { get; set; } = true;

    public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        Calls.Add($"{program} {string.Join(' ', arguments)}");

        if (program is "git")
        {
            if (arguments.Contains("push"))
            {
                BeforePush();
            }

            return _runner.RunAsync(program, arguments, workingDirectory, environment);
        }

        if (!IsGitHubInstalled)
        {
            throw new ProcessNotFoundException(program, new InvalidOperationException("not found"));
        }

        switch (arguments)
        {
            case ["repo", "view", ..]:
                return Task.FromResult(RepositoryAnswer);

            case ["pr", "create", ..]:
                PullRequestArguments = arguments;
                return Task.FromResult(PullRequestAnswer);

            default:
                throw new InvalidOperationException($"Not in the script: {Calls[^1]}");
        }
    }
}
