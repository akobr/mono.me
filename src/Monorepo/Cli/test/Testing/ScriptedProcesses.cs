using _42.Monorepo.Cli.Processes;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// Starts the real git, and answers instead of gh.
/// </summary>
internal sealed class ScriptedProcesses : IProcessRunner
{
    public const string PULL_REQUEST = "https://github.com/demo/shop/pull/7";

    private readonly ProcessRunner _runner;
    private readonly CancellationToken _stopping;

    /// <param name="stopping">Says that the tool was stopped with Ctrl+C.</param>
    public ScriptedProcesses(CancellationToken stopping)
    {
        _runner = ProcessRunners.Create(stopping);
        _stopping = stopping;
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

    /// <summary>
    /// Gets or sets what happens in the clone in the meantime, just after the push.
    /// </summary>
    public Action AfterPush { get; set; } = () => { };

    /// <summary>
    /// Gets or sets what happens just before a call of any program, which is given with its arguments in one line.
    /// </summary>
    public Action<string> BeforeCall { get; set; } = _ => { };

    /// <summary>
    /// Gets or sets a value indicating whether the connection breaks after the remote has taken a push.
    /// </summary>
    public bool IsAnswerOfPushLost { get; set; }

    public ProcessResult RepositoryAnswer { get; set; } = new(0, "https://github.com/demo/shop\n", string.Empty);

    public ProcessResult PullRequestAnswer { get; set; } = new(0, $"{PULL_REQUEST}\n", string.Empty);

    public bool IsGitHubInstalled { get; set; } = true;

    public async Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        Calls.Add($"{program} {string.Join(' ', arguments)}");
        BeforeCall(Calls[^1]);

        if (program is "git")
        {
            var isPush = arguments.Contains("push");

            if (isPush)
            {
                BeforePush();
            }

            var result = await _runner.RunAsync(program, arguments, workingDirectory, environment);

            if (isPush)
            {
                AfterPush();
            }

            return isPush && IsAnswerOfPushLost ? new ProcessResult(128, string.Empty, "fatal: the remote end hung up unexpectedly\n") : result;
        }

        if (!IsGitHubInstalled)
        {
            throw new ProcessNotFoundException(program, new InvalidOperationException("not found"));
        }

        switch (arguments)
        {
            case ["repo", "view", ..]:
                return RepositoryAnswer;

            case ["pr", "create", ..]:
                PullRequestArguments = arguments;
                _stopping.ThrowIfCancellationRequested();
                return PullRequestAnswer;

            default:
                throw new InvalidOperationException($"Not in the script: {Calls[^1]}");
        }
    }
}
