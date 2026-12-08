using System.Threading.Tasks;
using _42.CLI.Toolkit;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Views;

[Subcommand(
    typeof(ViewListCommand),
    typeof(ViewCreateCommand),
    typeof(ViewDeleteCommand),
    typeof(ViewRestoreCommand))]

[Command(CommandNames.VIEWS, Description = "List and manage the views of the project.")]
public class ViewCommand : IAsyncCommand
{
    private readonly CommandLineApplication _application;

    public ViewCommand(CommandLineApplication application)
    {
        _application = application;
    }

    public Task<int> OnExecuteAsync()
    {
        _application.ShowHelp();
        return Task.FromResult(ExitCodes.SUCCESS);
    }
}
