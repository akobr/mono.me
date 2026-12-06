using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;
using Alba.CsConsoleFormat;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Views;

[Command(CommandNames.LIST, Description = "List the views of the project.", ExtendedHelpText = HelpDetail)]
public class ViewListCommand : BaseContextCommand
{
    // After the options of 'sform story views list --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The registered views and default; --include-deleted adds the deleted views
        with when they were deleted and when their purge starts. The project is the
        one of -p, STORYTELLER_PROJECT or your default project; -v is not used.

        A user needs the Reader role on the project, and the Administrator role for
        --include-deleted. A machine needs no role but the scope Annotation.Read or
        Configuration.Read, and cannot use --include-deleted.
        """;

    private readonly IAnnotationsApiClient _annotationsApi;
    private readonly IProjectSettingsProvider _projectSettings;

    public ViewListCommand(
        IExtendedConsole console,
        ICommandContext context,
        IAnnotationsApiClient annotationsApi,
        IProjectSettingsProvider? projectSettings = null)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
        _projectSettings = projectSettings ?? BuiltInProjectSettings.Instance;
    }

    [Option("--include-deleted", CommandOptionType.NoValue, Description = "Also list the deleted views (for administrators).")]
    public bool IncludeDeleted { get; set; }

    protected override async Task<int> ExecuteAsync()
    {
        var views = await _annotationsApi.GetViewsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            includeDeleted: IncludeDeleted ? true : null);

        Console.WriteHeader("Views of ", $"{Context.OrganizationName}.{Context.ProjectName}".ThemedHighlight(Console.Theme));

        var list = views?.ToList() ?? [];

        if (list.Count == 0)
        {
            Console.WriteLine("No view is registered.".ThemedLowlight(Console.Theme));
            return ExitCodes.SUCCESS;
        }

        var display = await _projectSettings.GetDisplayAsync();

        if (IncludeDeleted)
        {
            Console.WriteTable(
                list,
                view => new[]
                {
                    CellOf(view.Name),
                    CellOf(view.IsDefault ? "yes" : string.Empty),
                    CellOf(view.IsRegistered ? "yes" : string.Empty),
                    CellOf(view.Created is { } created ? AuditConsoleExtensions.FormatTime(created.At, display) : string.Empty),
                    CellOf(view.Deletion is { } deletion ? AuditConsoleExtensions.FormatTime(deletion.DeletedAt, display) : string.Empty),
                    CellOf(view.Deletion is { } purge ? AuditConsoleExtensions.FormatTime(purge.PurgeAfter, display) : string.Empty),
                    CellOf(view.Description ?? string.Empty),
                },
                Headers("Name", "Default", "Registered", "Created", "Deleted", "Purged after", "Description"));
        }
        else
        {
            Console.WriteTable(
                list,
                view => new[]
                {
                    CellOf(view.Name),
                    CellOf(view.IsDefault ? "yes" : string.Empty),
                    CellOf(view.IsRegistered ? "yes" : string.Empty),
                    CellOf(view.Created is { } created ? AuditConsoleExtensions.FormatTime(created.At, display) : string.Empty),
                    CellOf(view.Description ?? string.Empty),
                },
                Headers("Name", "Default", "Registered", "Created", "Description"));
        }

        if (list.Any(view => view.Deletion is not null))
        {
            Console.WriteLine();
            Console.WriteLine("Restore a deleted view with 'sform story views restore <view>' until its purge starts.".ThemedLowlight(Console.Theme));
        }

        return ExitCodes.SUCCESS;
    }

    // A cell as the toolkit's table of texts makes it.
    private static Cell CellOf(string text)
    {
        return new Cell(text) { Stroke = LineThickness.None, Margin = new Thickness(1, 0) };
    }

    private static IEnumerable<IHeaderColumn> Headers(params string[] headers)
    {
        return headers.Select(header => new HeaderColumn(header));
    }
}
