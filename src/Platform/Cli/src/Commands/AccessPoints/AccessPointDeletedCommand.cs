using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using Alba.CsConsoleFormat;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.DELETED, Description = "List the deleted organizations and projects (for owners).", ExtendedHelpText = HelpDetail)]
public class AccessPointDeletedCommand : BaseCommand
{
    // After the options of 'sform account points deleted --help', as it is: the empty first line separates it from
    // them, and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The deletions whose purge has not ended, newest first: when each target was
        deleted and by whom, its status, when its purge starts, and whether it can
        be restored. They are listed until the purge removes them, after the
        restore window of the deployment or at once after a purge request.

        A user sees the deletions of the organizations they own, and of the
        projects they own or whose organization they own. A machine cannot list
        them, whatever its scopes.
        """;

    private readonly IAccessApiClient _accessApi;

    public AccessPointDeletedCommand(IExtendedConsole console, IAccessApiClient accessApi)
        : base(console)
    {
        _accessApi = accessApi;
    }

    public override async Task<int> OnExecuteAsync()
    {
        var list = await _accessApi.GetDeletionsAsync();
        var deletions = list.Items?.ToList() ?? [];

        Console.WriteHeader("Deleted organizations and projects");

        if (deletions.Count == 0)
        {
            Console.WriteLine("Nothing is deleted.".ThemedLowlight(Console.Theme));
            return ExitCodes.SUCCESS;
        }

        Console.WriteTable(
            deletions,
            deletion => new[]
            {
                CellOf(deletion.Key),
                CellOf(deletion.Kind == AccessPointDeletionKind.Organization ? "organization" : "project"),
                CellOf(AuditConsoleExtensions.FormatTime(deletion.DeletedAt)),
                CellOf(AuditConsoleExtensions.FormatActor(deletion.DeletedBy)),
                CellOf(DeletionConsoleExtensions.Describe(DeletionReceipt.Of(deletion).Status)),
                CellOf(deletion.PurgeRequestedAt is null ? AuditConsoleExtensions.FormatTime(deletion.PurgeAfter) : "now, requested"),
                CellOf(deletion.CanRestore ? "yes" : "no"),
            },
            Headers("Key", "Kind", "Deleted", "By", "Status", "Purged after", "Restorable"));

        Console.WriteLine();
        Console.WriteLine("Restore one with 'sform account points restore <key>', or purge it now with 'sform account points purge <key>'.".ThemedLowlight(Console.Theme));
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
