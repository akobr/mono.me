using System;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.DELETE, Description = "Delete an organization or a project (for owners).", ExtendedHelpText = HelpDetail)]
public class AccessPointDeleteCommand : BaseCommand
{
    // After the options of 'sform account points delete --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        It prints what the delete removes and asks you to type the key again; -y
        skips the question. An organization is deleted with every project in it.

        The target is gone from every list and refused at once. It can be restored
        until its purge starts, after the restore window of the deployment (14 days
        unless the deployment sets another); then the purge removes its
        annotations, configurations, key/value pairs, machines, keys, archives,
        invitations and memberships for good. The access audit stays. --purge-now
        starts the purge at once, and --wait waits until it ends. When the deleted
        project, or a project of the deleted organization, is your default
        project, sform clears it.

        A user needs the Owner role on the organization, or for a project on the
        project or its organization, and a recent sign-in. A machine cannot delete,
        whatever its scopes.
        """;

    private readonly IAccessApiClient _accessApi;
    private readonly IUserSettingsStore _settings;
    private readonly AccessDefaultOptions _accessDefault;
    private readonly IMachineSignIn? _machine;
    private readonly DeletionPolling _polling;
    private readonly TimeProvider _time;

    public AccessPointDeleteCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        IUserSettingsStore settings,
        IOptions<AccessDefaultOptions> accessDefaultOptions,
        IMachineSignIn? machine,
        DeletionPolling polling,
        TimeProvider? timeProvider = null)
        : base(console)
    {
        _accessApi = accessApi;
        _settings = settings;
        _accessDefault = accessDefaultOptions.Value;
        _machine = machine;
        _polling = polling;
        _time = timeProvider ?? TimeProvider.System;
    }

    [Argument(0, Description = "The key of the organization or of the project: <organization>[.<project>].")]
    public string Key { get; set; } = string.Empty;

    [Option("-y|--yes", CommandOptionType.NoValue, Description = "Don't ask to type the key.")]
    public bool Yes { get; set; }

    [Option("--purge-now", CommandOptionType.NoValue, Description = "Start the purge at once; after that, the target can't be restored.")]
    public bool PurgeNow { get; set; }

    [Option("--wait", CommandOptionType.NoValue, Description = "Wait until the purge ends.")]
    public bool Wait { get; set; }

    [Option("--timeout", CommandOptionType.SingleValue, ValueName = "minutes", Description = "Minutes to wait with --wait; the purge goes on after that.")]
    public int TimeoutMinutes { get; set; } = 60;

    public override async Task<int> OnExecuteAsync()
    {
        if (!AccessPointKeys.TryRead(Console, Key, CommandNames.DELETE, out var key))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        // The preview first: an unknown key, a missing role or a deleted target ends with its own code, also without a
        // terminal, and nothing is asked in vain.
        var preview = await _accessApi.GetAccessPointDeletionPreviewAsync(key);
        var subject = DeletionReceipt.SubjectOf(
            AccessPointKeys.IsOrganization(key) ? AccessPointDeletionKind.Organization : AccessPointDeletionKind.Project,
            key);
        Console.WriteDeletionPreview(subject, preview);

        if (!Yes)
        {
            Console.EnsureInteractive("the confirmation of the delete", "Pass -y|--yes to delete without asking.");

            if (!Console.ConfirmByTyping(key, $"Type the key '{key}' to delete {subject}"))
            {
                Console.WriteLine("Aborted, nothing was deleted.");
                return ExitCodes.WARNING_ABORTED;
            }
        }

        // The API compares the confirmation with the key as it stores it: the normalized key, never the typed text.
        var deletion = DeletionReceipt.Of(await _accessApi.DeleteAccessPointAsync(key, key));
        Console.WriteDeleted(deletion);
        new DeletedDefaults(Console, _settings, _accessDefault, _machine?.Settings).ForgetProject(key);

        if (PurgeNow)
        {
            try
            {
                deletion = DeletionReceipt.Of(await _accessApi.PurgeAccessPointAsync(key, key));
            }
            catch (ApiException)
            {
                // the delete stays: say so before the failure is reported
                Console.WriteLine($"{DeletionConsoleExtensions.Capitalize(subject)} is deleted, but its purge was not requested.");
                throw;
            }

            Console.WritePurgeRequested(deletion);
        }

        if (!Wait)
        {
            return ExitCodes.SUCCESS;
        }

        var deletionId = deletion.DeletionId;
        return await Console.WaitForPurgeAsync(
            _polling,
            async () => DeletionReceipt.Of(await _accessApi.GetAccessPointDeletionAsync(key, deletionId)),
            deletion,
            TimeSpan.FromMinutes(TimeoutMinutes),
            _time.GetUtcNow());
    }
}
