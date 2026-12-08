using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Views;

[Command(CommandNames.CREATE, Description = "Create a view (for administrators).", ExtendedHelpText = HelpDetail)]
public class ViewCreateCommand : BaseContextCommand
{
    // After the options of 'sform story views create --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The name takes 2 to 63 lower-case letters, digits or hyphens. A view also
        exists once data is written into it; a registered view is listed with its
        description even before it has data. The project is the one of -p,
        STORYTELLER_PROJECT or your default project; the view is the argument, and
        -v, when given, has to name the same view.

        A user needs the Administrator role on the project. A machine cannot create
        a view, whatever its scopes.
        """;

    private readonly IAnnotationsApiClient _annotationsApi;

    public ViewCreateCommand(IExtendedConsole console, ICommandContext context, IAnnotationsApiClient annotationsApi)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
    }

    [Argument(0, Description = "The name of the new view.")]
    public string View { get; set; } = string.Empty;

    [Option("-d|--description", CommandOptionType.SingleValue, Description = "What the view is for.")]
    public string? Description { get; set; }

    protected override async Task<int> ExecuteAsync()
    {
        if (!ViewArguments.TryRead(Console, View, ViewName, CommandNames.CREATE, out var view))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var projectKey = $"{Context.OrganizationName}.{Context.ProjectName}";

        // A name the API refuses (400 InvalidName), one that exists (409 ViewExists) or is deleted (409 ViewDeleted):
        // Program prints the server's message, with the restore command for a deleted view.
        var created = await _annotationsApi.CreateViewAsync(
            Context.OrganizationName,
            Context.ProjectName,
            new ViewCreate { Name = view, Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim() });

        Console.WriteLine($"Created the view '{created.Name ?? view}' in '{projectKey}'.");
        Console.WriteLine($"Work in it with -v {created.Name ?? view}, or make it your default with 'sform account set -p {projectKey} -v {created.Name ?? view}'.".ThemedLowlight(Console.Theme));
        return ExitCodes.SUCCESS;
    }
}
