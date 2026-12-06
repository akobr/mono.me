using System;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;

namespace _42.Platform.Cli.Commands.Views;

[Command(CommandNames.DELETE, Description = "Delete a view (for administrators).", ExtendedHelpText = HelpDetail)]
public class ViewDeleteCommand : BaseContextCommand
{
    // After the options of 'sform story views delete --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        It prints what the delete removes and asks you to type the view's name
        again; -y skips the question. The view default is never deleted.

        The view is gone from the lists and refused at once. It can be restored
        until its purge starts, after the restore window of the deployment (14 days
        unless the deployment sets another); then the purge removes its
        annotations, configurations, schemas, templates, key/value pairs with their
        audit, and its exports and imports for good. --purge-now starts the purge
        at once, and --wait waits until it ends. When the view is the default view
        of your default project, sform sets that back to default.

        The project is the one of -p, STORYTELLER_PROJECT or your default project;
        the view is the argument, and -v, when given, has to name the same view.

        A user needs the Administrator role on the project and a recent sign-in. A
        machine cannot delete a view, whatever its scopes.
        """;

    private readonly IAnnotationsApiClient _annotationsApi;
    private readonly IUserSettingsStore _settings;
    private readonly AccessDefaultOptions _accessDefault;
    private readonly IMachineSignIn? _machine;
    private readonly DeletionPolling _polling;
    private readonly IProjectSettingsProvider _projectSettings;
    private readonly TimeProvider _time;

    public ViewDeleteCommand(
        IExtendedConsole console,
        ICommandContext context,
        IAnnotationsApiClient annotationsApi,
        IUserSettingsStore settings,
        IOptions<AccessDefaultOptions> accessDefaultOptions,
        IMachineSignIn? machine,
        DeletionPolling polling,
        IProjectSettingsProvider? projectSettings = null,
        TimeProvider? timeProvider = null)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
        _settings = settings;
        _accessDefault = accessDefaultOptions.Value;
        _machine = machine;
        _polling = polling;
        _projectSettings = projectSettings ?? BuiltInProjectSettings.Instance;
        _time = timeProvider ?? TimeProvider.System;
    }

    [Argument(0, Description = "The name of the view to delete.")]
    public string View { get; set; } = string.Empty;

    [Option("-y|--yes", CommandOptionType.NoValue, Description = "Don't ask to type the view's name.")]
    public bool Yes { get; set; }

    [Option("--purge-now", CommandOptionType.NoValue, Description = "Start the purge at once; after that, the view can't be restored.")]
    public bool PurgeNow { get; set; }

    [Option("--wait", CommandOptionType.NoValue, Description = "Wait until the purge ends.")]
    public bool Wait { get; set; }

    [Option("--timeout", CommandOptionType.SingleValue, ValueName = "minutes", Description = "Minutes to wait with --wait; the purge goes on after that.")]
    public int TimeoutMinutes { get; set; } = 60;

    protected override async Task<int> ExecuteAsync()
    {
        if (!ViewArguments.TryRead(Console, View, ViewName, CommandNames.DELETE, out var view))
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (ViewArguments.IsDefault(view))
        {
            Console.WriteImportant($"The view '{Platform.Storyteller.Constants.DefaultViewName}' belongs to every project and is never deleted.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var organization = Context.OrganizationName;
        var project = Context.ProjectName;
        var subject = $"the view '{view}' of '{organization}.{project}'";
        var display = await _projectSettings.GetDisplayAsync();

        // The preview first: an unknown view, a missing role or a deleted target ends with its own code, also without a
        // terminal, and nothing is asked in vain.
        var preview = await _annotationsApi.GetViewDeletionPreviewAsync(organization, project, view);
        Console.WriteDeletionPreview(subject, preview, display);

        if (!Yes)
        {
            Console.EnsureInteractive("the confirmation of the delete", "Pass -y|--yes to delete without asking.");

            if (!Console.ConfirmByTyping(view, $"Type the view's name '{view}' to delete {subject}"))
            {
                Console.WriteLine("Aborted, nothing was deleted.");
                return ExitCodes.WARNING_ABORTED;
            }
        }

        // The API compares the confirmation with the view as routed: the name given, never the typed text.
        var deletion = DeletionReceipt.Of(await _annotationsApi.DeleteViewAsync(organization, project, view, view));
        Console.WriteDeleted(deletion, display);
        new DeletedDefaults(Console, _settings, _accessDefault, _machine?.Settings).ForgetView(organization, project, view);

        if (PurgeNow)
        {
            try
            {
                deletion = DeletionReceipt.Of(await _annotationsApi.PurgeViewAsync(organization, project, view, view));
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
            async () => DeletionReceipt.Of(await _annotationsApi.GetViewDeletionAsync(organization, project, view, deletionId)),
            deletion,
            TimeSpan.FromMinutes(TimeoutMinutes),
            _time.GetUtcNow(),
            display);
    }
}
