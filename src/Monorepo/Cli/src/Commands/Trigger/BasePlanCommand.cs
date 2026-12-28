using System.IO;
using System.IO.Abstractions;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

/// <summary>
/// The base of the commands that work with the plan of the checked-out commit.
/// </summary>
public abstract class BasePlanCommand : BaseTriggerCommand
{
    protected BasePlanCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerPlanService planService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem)
        : base(console, context, processEnvironment, fileSystem)
    {
        PlanService = planService;
    }

    [Option("-b|--base", CommandOptionType.SingleValue, Description = "The commit, branch or tag to compare with; only for a local run. The default is the default branch.")]
    public string? BaseRevision { get; set; }

    [Option("-c|--context", CommandOptionType.SingleValue, Description = "Where the range of commits comes from. The default is auto: GitHub in a job of GitHub Actions, else local.")]
    public TriggerContextSource ContextSource { get; set; }

    protected ITriggerPlanService PlanService { get; }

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
