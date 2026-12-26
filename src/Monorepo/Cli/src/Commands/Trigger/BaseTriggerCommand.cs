using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Ranges;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

/// <summary>
/// The base of the commands for triggers. They write plain lines instead of rendered documents, which need a real console, and
/// everything they show goes through <see cref="LogText"/>.
/// </summary>
public abstract class BaseTriggerCommand : BaseCommand
{
    protected BaseTriggerCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerPlanService planService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem)
        : base(console, context)
    {
        PlanService = planService;
        ProcessEnvironment = processEnvironment;
        FileSystem = fileSystem;
    }

    [Option("-b|--base", CommandOptionType.SingleValue, Description = "The commit, branch or tag to compare with; only for a local run. The default is the default branch.")]
    public string? BaseRevision { get; set; }

    [Option("-c|--context", CommandOptionType.SingleValue, Description = "Where the range of commits comes from. The default is auto: GitHub in a job of GitHub Actions, else local.")]
    public TriggerContextSource ContextSource { get; set; }

    protected ITriggerPlanService PlanService { get; }

    protected IProcessEnvironment ProcessEnvironment { get; }

    protected IFileSystem FileSystem { get; }

    protected override async Task<int> ExecuteAsync()
    {
        try
        {
            return await ExecuteTriggerAsync();
        }
        catch (TriggerException exception)
        {
            WriteErrors(exception.Messages);
            return ExitCodes.ERROR_WRONG_INPUT;
        }
    }

    protected abstract Task<int> ExecuteTriggerAsync();

    protected void WriteLine(string line)
    {
        Console.Console.Out.WriteLine(LogText.CreateLine(line));
    }

    protected void WriteErrors(IEnumerable<string> messages)
    {
        var isGitHub = GitHubActionsContextProvider.IsActive(ProcessEnvironment);

        foreach (var message in messages)
        {
            if (isGitHub)
            {
                WriteAnnotation("error", message);
                continue;
            }

            Console.Console.Error.WriteLine(LogText.CreateLine($"Error: {message}"));
        }
    }

    protected void WriteAnnotation(string level, string message)
    {
        Console.Console.Out.WriteLine(LogText.CreateAnnotation(level, message));
    }

    protected string ReadFile(string path)
    {
        try
        {
            return FileSystem.File.ReadAllText(path);
        }
        catch (System.Exception exception) when (exception is IOException or System.UnauthorizedAccessException)
        {
            throw new TriggerException($"'{path}' cannot be read: {exception.Message}");
        }
    }
}
