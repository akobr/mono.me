using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Ranges;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

[Command(CommandNames.PLAN, Description = "Show which events start for the commits, and why. Nothing runs.")]
public class TriggerPlanCommand : BaseTriggerCommand
{
    public TriggerPlanCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerPlanService planService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem)
        : base(console, context, planService, processEnvironment, fileSystem)
    {
        // no operation
    }

    [Option("-j|--json", CommandOptionType.SingleValue, Description = "Write the plan as JSON into a file.")]
    public string? JsonFile { get; set; }

    [Option("-m|--markdown", CommandOptionType.SingleValue, Description = "Write the plan as Markdown into a file.")]
    public string? MarkdownFile { get; set; }

    [Option("-e|--explain", CommandOptionType.NoValue, Description = "Show every affected item with its reasons, and the changed files.")]
    public bool Explain { get; set; }

    protected override Task<int> ExecuteTriggerAsync()
    {
        var plan = PlanService.CreatePlan(ContextSource, BaseRevision);

        WriteFile(JsonFile, TriggerPlanSerializer.Serialize(plan));
        WriteFile(MarkdownFile, TriggerPlanWriter.CreateMarkdown(plan));

        foreach (var line in TriggerPlanWriter.CreateText(plan, Explain))
        {
            WriteLine(line);
        }

        if (GitHubActionsContextProvider.IsActive(ProcessEnvironment))
        {
            foreach (var problem in plan.Problems)
            {
                WriteAnnotation("error", problem);
            }
        }

        // A pushed commit cannot change any more, so what is right in it still runs. The workflow fails by the problems of the plan.
        var canBeFixed = plan.Context.Local || plan.Context.Kind is TriggerKind.PullRequest;

        return Task.FromResult(plan.Problems.Count > 0 && canBeFixed
            ? ExitCodes.ERROR_WRONG_INPUT
            : ExitCodes.SUCCESS);
    }

    private void WriteFile(string? path, string content)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var fullPath = FileSystem.Path.GetFullPath(path);

            // The root of a drive has none.
            if (FileSystem.Path.GetDirectoryName(fullPath) is { Length: > 0 } folder)
            {
                FileSystem.Directory.CreateDirectory(folder);
            }

            FileSystem.File.WriteAllText(fullPath, content);
        }
        catch (System.Exception exception) when (exception is System.IO.IOException or System.UnauthorizedAccessException)
        {
            throw new TriggerException($"'{path}' cannot be written: {exception.Message}");
        }
    }
}
