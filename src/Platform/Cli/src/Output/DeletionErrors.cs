using _42.Platform.Storyteller.Sdk;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Cli.Output;

// The refusals about a deleted organization, project or view, and about their delete, restore and purge (spec 424-390,
// 18): the line that says what helps, after the server's message and code. The exit code stays the one of the status
// (KeyValueConsoleExtensions.ExitCodeOf): 2 for these 4xx.
public static class DeletionErrors
{
    public const string OrganizationDeleted = "OrganizationDeleted";
    public const string ProjectDeleted = "ProjectDeleted";
    public const string ViewDeleted = "ViewDeleted";
    public const string DeletionInProgress = "DeletionInProgress";
    public const string ExhibitionInUse = "ExhibitionInUse";
    public const string DefaultViewProtected = "DefaultViewProtected";
    public const string ConfirmationRequired = "ConfirmationRequired";
    public const string TargetNotDeleted = "TargetNotDeleted";

    // A 404 (or the 409 of a create) whose code says that the target or an ancestor is deleted, not missing. Both shapes
    // of the error are read (ReadError), as most operations do not declare the status and leave the body as text.
    public static bool IsDeletedTarget(this ApiException exception)
    {
        if (exception.StatusCode is not (404 or 409))
        {
            return false;
        }

        var (_, errorCode) = KeyValueConsoleExtensions.ReadError(exception);
        return errorCode is OrganizationDeleted or ProjectDeleted or ViewDeleted;
    }

    // What helps with the refusal of the code, or null for any other code.
    public static string? HintOf(ApiException exception, string? errorCode)
    {
        return errorCode switch
        {
            OrganizationDeleted or ProjectDeleted or ViewDeleted => RestoreHint(errorCode, ReadNotice(exception)),
            DeletionInProgress => "The purge cannot be stopped; 'sform account points deleted', or for a view 'sform story views list --include-deleted', shows it.",
            ExhibitionInUse => "The deployment shows it as its exhibition; an operator has to change the Exhibition settings of the API first.",
            DefaultViewProtected => "Every project keeps its view 'default'; 'sform story views list' shows the others.",
            ConfirmationRequired => "The confirmation names the target as the API stores it, in lower case; check the name with 'sform account points' or 'sform story views list'.",
            TargetNotDeleted => "Only a deleted target is purged: delete it first with 'sform account points delete' or 'sform story views delete'.",
            _ => null,
        };
    }

    // The notice in Details of a 404 …Deleted: the target, when it was deleted, and until when it can be restored.
    internal static DeletionNotice? ReadNotice(ApiException exception)
    {
        var details = exception is ApiException<ErrorResponse> { Result: { } error }
            ? ToToken(error.Details)
            : ReadBodyDetails(exception.Response);

        if (details is not JObject)
        {
            return null;
        }

        try
        {
            return details.ToObject<DeletionNotice>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Who restores it, with which command, and until when; the person who reads it may not be the one who can.
    private static string RestoreHint(string errorCode, DeletionNotice? notice)
    {
        var until = notice is { PurgeAfter: var purgeAfter } && purgeAfter != default
            ? $" until {AuditConsoleExtensions.FormatTime(purgeAfter)}"
            : " until its purge starts";

        if (errorCode == ViewDeleted)
        {
            var view = notice?.View is { Length: > 0 } name ? name : "<view>";
            var project = notice is { Organization.Length: > 0, Project.Length: > 0 } ? $" -p {notice.Organization}.{notice.Project}" : string.Empty;
            return $"An Administrator of the project can restore it with 'sform story views restore {view}{project}'{until}.";
        }

        var key = errorCode == OrganizationDeleted
            ? notice?.Organization is { Length: > 0 } organization ? organization : "<organization>"
            : notice is { Organization.Length: > 0, Project.Length: > 0 } ? $"{notice.Organization}.{notice.Project}" : "<organization>.<project>";
        return $"An Owner can restore it with 'sform account points restore {key}'{until}.";
    }

    private static JToken? ToToken(object? details)
    {
        return details switch
        {
            null => null,
            JToken token => token,
            _ => JToken.FromObject(details),
        };
    }

    private static JToken? ReadBodyDetails(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JObject.Parse(body)["Details"];
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
