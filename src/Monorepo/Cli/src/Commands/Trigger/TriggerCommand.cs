using System.Threading.Tasks;
using _42.CLI.Toolkit;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

[Command(CommandNames.TRIGGER, Description = "Decide by the commits which builds to run.")]
[Subcommand(typeof(TriggerPlanCommand), typeof(TriggerRunCommand), typeof(TriggerHistoryCommand))]
public class TriggerCommand(CommandLineApplication application) : IAsyncCommand
{
    public Task<int> OnExecuteAsync()
    {
        // No question as in other parent commands: these commands are made for a CI job, which cannot answer.
        application.ShowHelp();
        return Task.FromResult(ExitCodes.SUCCESS);
    }
}
