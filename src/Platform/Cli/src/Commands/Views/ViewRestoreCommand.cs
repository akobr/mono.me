using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Views;

[Command(CommandNames.RESTORE, Description = "Restore a deleted view (for administrators).", ExtendedHelpText = HelpDetail)]
public class ViewRestoreCommand : BaseContextCommand
{
    // After the options of 'sform story views restore --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The view comes back with all its data while its purge has not started:
        until the end of the restore window, or later while the purge has not
        claimed it. A view that was registered is registered again.

        The project is the one of -p, STORYTELLER_PROJECT or your default project;
        the view is the argument, and -v, when given, has to name the same view.

        A user needs the Administrator role on the project and a recent sign-in. A
        machine cannot restore a view, whatever its scopes.
        """;

    private readonly IAnnotationsApiClient _annotationsApi;

    public ViewRestoreCommand(IExtendedConsole console, ICommandContext context, IAnnotationsApiClient annotationsApi)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
    }

    [Argument(0, Description = "The name of the deleted view.")]
    public string View { get; set; } = string.Empty;

    protected override async Task<int> ExecuteAsync()
    {
        if (!ViewArguments.TryRead(Console, View, ViewName, CommandNames.RESTORE, out var view))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (ViewArguments.IsDefault(view))
        {
            Console.WriteImportant($"The view '{Platform.Storyteller.Constants.DefaultViewName}' is never deleted, so there is nothing to restore.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        // The restore takes the view's name as its confirmation too; a view that is not deleted is answered as it is.
        var restored = await _annotationsApi.RestoreViewAsync(Context.OrganizationName, Context.ProjectName, view, view);
        Console.WriteLine($"Restored the view '{restored.Name ?? view}' of '{Context.OrganizationName}.{Context.ProjectName}'.");
        return ExitCodes.SUCCESS;
    }
}
