using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.RESTORE, Description = "Restore a deleted organization or project (for owners).", ExtendedHelpText = HelpDetail)]
public class AccessPointRestoreCommand : BaseCommand
{
    // After the options of 'sform account points restore --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The organization or the project comes back with everything in it while its
        purge has not started: until the end of the restore window, or later while
        the purge has not claimed it. An organization brings back its projects, but
        not those that were deleted on their own before it.

        A user needs the Owner role on the organization, or for a project on the
        project or its organization, and a recent sign-in. A machine cannot
        restore, whatever its scopes.
        """;

    private readonly IAccessApiClient _accessApi;

    public AccessPointRestoreCommand(IExtendedConsole console, IAccessApiClient accessApi)
        : base(console)
    {
        _accessApi = accessApi;
    }

    [Argument(0, Description = "The key of the deleted organization or project: <organization>[.<project>].")]
    public string Key { get; set; } = string.Empty;

    public override async Task<int> OnExecuteAsync()
    {
        if (!AccessPointKeys.TryRead(Console, Key, CommandNames.RESTORE, out var key))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var isOrganization = AccessPointKeys.IsOrganization(key);
        var subject = DeletionReceipt.SubjectOf(isOrganization ? AccessPointDeletionKind.Organization : AccessPointDeletionKind.Project, key);

        // The restore takes the key as its confirmation too; a target that is not deleted is answered as it is.
        await _accessApi.RestoreAccessPointAsync(key, key);
        Console.WriteLine($"Restored {subject}.");

        if (isOrganization)
        {
            Console.WriteLine("Its projects that were deleted on their own before stay deleted; 'sform account points deleted' lists them.".ThemedLowlight(Console.Theme));
        }

        return ExitCodes.SUCCESS;
    }
}
