using System.Threading.Tasks;
using _42.CLI.Toolkit;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Storyteller.DbCreator.Commands;

[Command(Name, Description = "What only the operator of the platform does with an organization.")]
[Subcommand(typeof(OrganizationTypeCommand))]
public class OrganizationCommand : IAsyncCommand
{
    public const string Name = "organization";

    private readonly CommandLineApplication _application;

    public OrganizationCommand(CommandLineApplication application)
    {
        _application = application;
    }

    public Task<int> OnExecuteAsync()
    {
        _application.ShowHelp();
        return Task.FromResult(ExitCodes.SUCCESS);
    }
}
