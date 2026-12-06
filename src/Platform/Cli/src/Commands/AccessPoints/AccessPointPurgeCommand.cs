using System;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using DeletionStatus = _42.Platform.Storyteller.DeletionStatus;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.PURGE, Description = "Purge a deleted organization or project now (for owners).", ExtendedHelpText = HelpDetail)]
public class AccessPointPurgeCommand : BaseCommand
{
    // After the options of 'sform account points purge --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        It asks you to type the key again; -y skips the question. The purge skips
        the rest of the restore window: it starts within a few minutes, never
        earlier than two minutes after the delete, and once it starts, the target
        can no longer be restored. It removes the annotations, configurations,
        key/value pairs, machines, keys, archives, invitations and memberships for
        good; the access audit stays. --wait waits until it ends.

        A user needs the Owner role on the organization, or for a project on the
        project or its organization, and a recent sign-in. A machine cannot purge,
        whatever its scopes.
        """;

    private readonly IAccessApiClient _accessApi;
    private readonly DeletionPolling _polling;
    private readonly TimeProvider _time;

    public AccessPointPurgeCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        DeletionPolling polling,
        TimeProvider? timeProvider = null)
        : base(console)
    {
        _accessApi = accessApi;
        _polling = polling;
        _time = timeProvider ?? TimeProvider.System;
    }

    [Argument(0, Description = "The key of the deleted organization or project: <organization>[.<project>].")]
    public string Key { get; set; } = string.Empty;

    [Option("-y|--yes", CommandOptionType.NoValue, Description = "Don't ask to type the key.")]
    public bool Yes { get; set; }

    [Option("--wait", CommandOptionType.NoValue, Description = "Wait until the purge ends.")]
    public bool Wait { get; set; }

    [Option("--timeout", CommandOptionType.SingleValue, ValueName = "minutes", Description = "Minutes to wait with --wait; the purge goes on after that.")]
    public int TimeoutMinutes { get; set; } = 60;

    public override async Task<int> OnExecuteAsync()
    {
        if (!AccessPointKeys.TryRead(Console, Key, CommandNames.PURGE, out var key))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        // The deletion first: a target that is not deleted, or purged already, ends with its own code, also without a
        // terminal. For a project of a deleted organization the API answers the organization's deletion.
        var latest = await _accessApi.GetAccessPointDeletionAsync(key);

        if (!string.Equals(latest.Key, key, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteImportant($"'{key}' is in the deleted organization '{latest.Key}': purge the organization with 'sform account points purge {latest.Key}'.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var current = DeletionReceipt.Of(latest);

        switch (current.Status)
        {
            case DeletionStatus.Restored:
                Console.WriteImportant($"{DeletionConsoleExtensions.Capitalize(current.Subject)} is not deleted: it was restored. Delete it first with 'sform account points delete {key}'.");
                return ExitCodes.ERROR_WRONG_INPUT;

            case DeletionStatus.Purged:
                Console.WriteLine($"{DeletionConsoleExtensions.Capitalize(current.Subject)} is purged already.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
        }

        Console.WriteLine($"{DeletionConsoleExtensions.Capitalize(current.Subject)} was deleted on {AuditConsoleExtensions.FormatTime(current.DeletedAt)} by {AuditConsoleExtensions.FormatActor(current.DeletedBy)}.");

        // Only a pending purge that nobody has asked for yet can still be restored: the question is about that.
        if (current is { Status: DeletionStatus.Pending, PurgeRequestedAt: null } && !Yes)
        {
            Console.EnsureInteractive("the confirmation of the purge", "Pass -y|--yes to purge without asking.");

            if (!Console.ConfirmByTyping(key, $"Type the key '{key}' to purge {current.Subject} now"))
            {
                Console.WriteLine("Aborted, nothing was purged.");
                return ExitCodes.WARNING_ABORTED;
            }
        }

        var deletion = DeletionReceipt.Of(await _accessApi.PurgeAccessPointAsync(key, key));
        Console.WritePurgeRequested(deletion);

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
