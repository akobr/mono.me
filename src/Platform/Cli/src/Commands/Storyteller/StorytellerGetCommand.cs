using System.IO.Abstractions;
using System.Net;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Storyteller;

[Command(CommandNames.GET, Description = "Retrieve a specific annotation.")]
public class StorytellerGetCommand : BaseContextCommand
{
    private readonly IAnnotationsApiClient _annotationsApi;
    private readonly IFileSystem _fileSystem;
    private readonly IProjectSettingsProvider _projectSettings;

    public StorytellerGetCommand(
        IExtendedConsole console,
        ICommandContext context,
        IAnnotationsApiClient annotationsApi,
        IFileSystem fileSystem,
        IProjectSettingsProvider? projectSettings = null)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
        _fileSystem = fileSystem;
        _projectSettings = projectSettings ?? BuiltInProjectSettings.Instance;
    }

    [Argument(0, Description = "An annotation key to get.")]
    public string AnnotationKey { get; set; } = string.Empty;

    [Option("-e|--export", CommandOptionType.SingleValue, Description = "Specify a file where the retrieved configuration will be saved.")]
    public string ExportFilePath { get; set; }

    public bool IsExportRequested => !string.IsNullOrWhiteSpace(ExportFilePath);

    protected override async Task<int> ExecuteAsync()
    {
        if (string.IsNullOrWhiteSpace(AnnotationKey))
        {
            Console.WriteImportant("Please specify annotation key.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        Annotation annotation;

        try
        {
            annotation = await _annotationsApi.GetAnnotationAsync(
                Context.OrganizationName,
                Context.ProjectName,
                Context.ViewName,
                AnnotationKey,
                includeInactive: true);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            // a deleted annotation reads as missing; say so, with the way back
            Annotation? deleted;

            try
            {
                deleted = await _annotationsApi.TryGetDeletedAnnotationAsync(
                    Context.OrganizationName,
                    Context.ProjectName,
                    Context.ViewName,
                    AnnotationKey);
            }
            catch (ApiException lookup) when (lookup.StatusCode is not ((int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden))
            {
                // a key without a dot matches no route of the read (the host's 404), and the lookup of the deleted
                // annotation, whose route takes any text, refuses it with 400 InvalidKey
                return Console.WriteApiError(lookup);
            }

            var display = deleted?.Deletion is null ? ProjectDisplay.BuiltIn : await _projectSettings.GetDisplayAsync();

            Console.WriteLine(deleted?.Deletion is { } deletion
                ? $"The annotation '{AnnotationKey}' is deleted ({AuditConsoleExtensions.FormatDeletion(deletion, display)})"
                  + (deletion.PurgeAt is { } purgeAt ? $" and will be purged on {AuditConsoleExtensions.FormatDate(purgeAt, display)}" : string.Empty)
                  + $". Restore it with 'sform story restore {AnnotationKey}'."
                : $"The annotation '{AnnotationKey}' has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode is not ((int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden))
        {
            // for example 400 InvalidKey of a key the API cannot parse: the server's message and code, exit code 2
            return Console.WriteApiError(e);
        }

        Console.WriteJson(annotation);

        if (IsExportRequested)
        {
            Console.WriteJsonToFile(annotation, ExportFilePath, _fileSystem);
        }

        return ExitCodes.SUCCESS;
    }
}

