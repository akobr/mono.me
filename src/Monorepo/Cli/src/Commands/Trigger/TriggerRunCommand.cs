using System.Collections.Generic;
using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Scripting;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Execution;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

[Command(CommandNames.RUN, Description = "Run the script of one event of the plan.")]
public class TriggerRunCommand : BaseTriggerCommand
{
    private readonly IScriptingService _scripting;

    public TriggerRunCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerPlanService planService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem,
        IScriptingService scripting)
        : base(console, context, planService, processEnvironment, fileSystem)
    {
        _scripting = scripting;
    }

    [Option("-e|--event", CommandOptionType.SingleValue, Description = "The name of the event.")]
    public string? EventName { get; set; }

    [Option("-i|--item", CommandOptionType.SingleValue, Description = "The path of the item that declares the event.")]
    public string? ItemPath { get; set; }

    [Option("-p|--plan", CommandOptionType.SingleValue, Description = "The JSON file of the plan. Without it the plan is created again.")]
    public string? PlanFile { get; set; }

    protected override Task<int> ExecuteTriggerAsync()
    {
        if (string.IsNullOrWhiteSpace(EventName) || string.IsNullOrWhiteSpace(ItemPath))
        {
            throw new TriggerException("The event and the item are missing: --event <name> --item <path>.");
        }

        var plan = GetPlan();
        var itemPath = RepositoryPath.Normalize(ItemPath);
        var planned = plan.FindEvent(EventName, itemPath)
            ?? throw new TriggerException($"The plan does not start the event '{EventName}' for '{itemPath}'.");

        var environment = EventEnvironment.Create(planned, ProcessEnvironment);
        Context.ReInitialize(planned.Item);
        var item = Context.Item;

        if (RepositoryPath.Normalize(item.Record.RepoRelativePath) != planned.Item)
        {
            throw new TriggerException($"The item '{planned.Item}' is not in the working tree.");
        }

        var script = _scripting.FindScript(item, planned.Script);

        if (string.IsNullOrWhiteSpace(script))
        {
            throw new TriggerException($"There is no script '{planned.Script}' for '{planned.Item}'.");
        }

        WriteLine($"{planned.Event} {planned.Item}: {planned.Reason}");
        return _scripting.ExecuteScriptAsync(new ScriptContext(item, script: script) { Environment = environment });
    }

    private TriggerPlan GetPlan()
    {
        if (string.IsNullOrWhiteSpace(PlanFile))
        {
            return PlanService.CreatePlan(ContextSource, BaseRevision);
        }

        if (BaseRevision is not null || ContextSource is not TriggerContextSource.Auto)
        {
            throw new TriggerException("--base and --context choose the commits of a new plan; the one of --plan has them already.");
        }

        var plan = TriggerPlanSerializer.Deserialize(ReadFile(PlanFile));
        PlanService.EnsureCurrent(plan);
        return plan;
    }
}
