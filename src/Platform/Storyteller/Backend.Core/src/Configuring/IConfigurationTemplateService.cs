using _42.Platform.Storyteller.Transferring;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Configuring;

public interface IConfigurationTemplateService
{
    Task<ConfigurationTemplate?> GetTemplateAsync(string organization, string project, string view, string annotationType);

    // The templates of the view without their content.
    Task<IReadOnlyList<ConfigurationTemplateSummary>> ListTemplatesAsync(string organization, string project, string view);

    Task<ConfigurationTemplate> CreateOrUpdateTemplateAsync(string organization, string project, string view, string annotationType, JObject value, AuditActor actor);

    Task<ConfigurationTemplate> PatchTemplateAsync(string organization, string project, string view, string annotationType, JArray patchOperations, AuditActor actor);

    // The actor, when known, is the one of the change records of the configurations the delete invalidates.
    Task<bool> DeleteTemplateAsync(string organization, string project, string view, string annotationType, AuditActor? actor = null);

    Task<IReadOnlyCollection<ConfigurationVersion>> GetTemplateVersionsAsync(string organization, string project, string view, string annotationType);

    Task<ConfigurationTemplate?> GetTemplateVersionContentAsync(string organization, string project, string view, string annotationType, uint version);

    Task<DiffResult> GetTemplateVersionChangesAsync(string organization, string project, string view, string annotationType, uint version);

    Task<DiffResult> GetTemplateVersionChangesAsync(string organization, string project, string view, string annotationType, uint fromVersion, uint toVersion);

    // Stores the content of a version as a new version, whole and as stored, also after a delete; the new version
    // records RestoredFrom. An unknown or expired version throws NotFoundException (VersionNotFound). The current
    // version, or one whose content the current version has, changes nothing (Unchanged).
    Task<VersionRestoreResult> RestoreTemplateVersionAsync(string organization, string project, string view, string annotationType, uint version, AuditActor actor);

    // The templates of a view and their versions still in the history, one per type code, for an export. An empty
    // document is not a version; a deleted template has versions but no current document.
    Task<IReadOnlyList<TemplateHistory>> GetTemplateHistoriesAsync(
        string organization,
        string project,
        string view,
        CancellationToken cancellationToken = default);

    // Replaces the template of the type with the given document as a new version, unless it is equal (an import).
    // $remove and $patch apply to the document alone, as on a create. An empty document is skipped (a template is
    // cleared by a delete), and with Skip so is a different stored template. Templates have no schema, so Force does
    // not apply.
    Task<ViewImportResult> ImportTemplateAsync(
        string organization,
        string project,
        string view,
        string annotationType,
        JObject content,
        ViewImportOptions options);
}
