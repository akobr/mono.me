using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Cli.Commands.Schemas;

internal static class SchemaOperations
{
    // The --format of the diffs that sform writes itself: the API's text/plain answer does not reach it.
    internal const string UnifiedFormat = "unified";

    public static async Task<int> GetAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int? version)
    {
        var subject = Describe(layer, annotationType, annotationKey);

        try
        {
            var data = version.HasValue
                ? await GetVersionAsync(api, context, layer, annotationType, annotationKey, version.Value)
                : await GetCurrentAsync(api, context, layer, annotationType, annotationKey);

            console.WriteJson(data);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine(version.HasValue
                ? $"The version {version} of the schema for {subject} has not been found."
                : $"The schema for {subject} has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        return ExitCodes.SUCCESS;
    }

    public static async Task<int> SetAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        JObject content,
        bool force)
    {
        try
        {
            var saved = await SetCurrentAsync(api, context, layer, annotationType, annotationKey, force, content);
            console.WriteJson(saved);
            WriteForced(console, saved.Version, force, includeVersionLine: true);
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        return ExitCodes.SUCCESS;
    }

    public static async Task<int> EditAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        IEditorService editorService,
        EditorOptions editorOptions,
        IFileSystem fileSystem,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        bool force,
        bool confirm = true)
    {
        // The changes are confirmed before they are saved: without a terminal, fail before any call or editor.
        if (confirm)
        {
            console.EnsureInteractive("the confirmation of the changes", "Pass -y|--yes to save them without asking.");
        }

        var subject = Describe(layer, annotationType, annotationKey);
        ConfigurationSchema current;

        try
        {
            current = await GetCurrentAsync(api, context, layer, annotationType, annotationKey);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine($"The schema for {subject} has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        var result = await editorService.EditJsonAsync(
            console,
            editorOptions,
            ToJObject(current.Content),
            EditorFilePrefix(layer, context.ViewName, annotationType, annotationKey),
            false,
            confirm);

        if (result.Edited is null)
        {
            return result.ExitCode;
        }

        ConfigurationSchema saved;

        try
        {
            saved = await SetCurrentAsync(api, context, layer, annotationType, annotationKey, force, result.Edited);
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            var exitCode = WriteApiError(console, e);
            KeepEdit(console, fileSystem, context, layer, annotationType, annotationKey, force, result.Edited);
            return exitCode;
        }
        catch
        {
            // a 401 or a network error: the top level reports it, after the edit is kept
            KeepEdit(console, fileSystem, context, layer, annotationType, annotationKey, force, result.Edited);
            throw;
        }

        console.WriteImportant($"Schema for {subject} has been saved (version {saved.Version}).");
        WriteForced(console, saved.Version, force, includeVersionLine: false);
        return ExitCodes.SUCCESS;
    }

    public static async Task<int> DeleteAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey)
    {
        var subject = Describe(layer, annotationType, annotationKey);

        try
        {
            await DeleteCurrentAsync(api, context, layer, annotationType, annotationKey);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine($"The schema for {subject} has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        console.WriteImportant($"The schema for {subject} has been deleted.");
        return ExitCodes.SUCCESS;
    }

    public static async Task<int> VersionsAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        IProjectSettingsProvider? projectSettings = null)
    {
        var subject = Describe(layer, annotationType, annotationKey);
        ICollection<ConfigurationVersion> versions;

        try
        {
            versions = await GetVersionsAsync(api, context, layer, annotationType, annotationKey);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine($"The schema for {subject} has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        console.WriteHeader($"Versions of the schema for {subject}");

        if (versions.Count < 1)
        {
            console.WriteLine("The schema has no versions.".ThemedLowlight(console.Theme));
            return ExitCodes.SUCCESS;
        }

        console.WriteVersions(versions, await (projectSettings ?? BuiltInProjectSettings.Instance).GetDisplayAsync());
        return ExitCodes.SUCCESS;
    }

    // Stores the content of a version as the new version of the schema: "Restored vN of the schema for … as vM." (0), or
    // nothing changed (42); a refusal as the other writes (VersionRestoreConsole.RestoreVersionAsync).
    public static Task<int> RestoreAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int version,
        bool force)
    {
        var subject = $"the schema for {Describe(layer, annotationType, annotationKey)}";
        return console.RestoreVersionAsync(
            subject,
            () => RestoreVersionAsync(api, context, layer, annotationType, annotationKey, version, force));
    }

    public static async Task<int> DiffAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        string? toVersion,
        string? fromVersion,
        string? format)
    {
        var subject = Describe(layer, annotationType, annotationKey);

        if (!string.IsNullOrWhiteSpace(toVersion) && !int.TryParse(toVersion, out _))
        {
            console.WriteLine($"ToVersion '{toVersion}' is not a valid integer.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (!string.IsNullOrWhiteSpace(fromVersion) && !int.TryParse(fromVersion, out _))
        {
            console.WriteLine($"FromVersion '{fromVersion}' is not a valid integer.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        // The API answers ?format=unified as text/plain, which the typed client of the SDK reads as a failed call (an
        // ApiException of a 200): sform asks for the JSON diff and writes the unified text itself, as the API would.
        var isUnified = string.Equals(format?.Trim(), UnifiedFormat, StringComparison.OrdinalIgnoreCase);
        var responseFormat = isUnified || string.IsNullOrWhiteSpace(format) ? null : format;

        try
        {
            DiffResult diff;

            if (int.TryParse(toVersion, out var to))
            {
                diff = int.TryParse(fromVersion, out var from)
                    ? await DiffCustomAsync(api, context, layer, annotationType, annotationKey, to, from, responseFormat)
                    : await DiffVersionAsync(api, context, layer, annotationType, annotationKey, to, responseFormat);
            }
            else
            {
                var versions = await GetVersionsAsync(api, context, layer, annotationType, annotationKey);

                if (versions.Count == 0)
                {
                    console.WriteLine($"The schema for {subject} has no versions.");
                    return ExitCodes.ERROR_WRONG_INPUT;
                }

                var latestVersion = versions.Max(version => version.Version);
                diff = await DiffVersionAsync(api, context, layer, annotationType, annotationKey, latestVersion, responseFormat);
            }

            if (isUnified)
            {
                console.WriteUnifiedDiff(diff);
            }
            else
            {
                console.WriteDiffResult(diff);
            }
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine($"The schema for {subject} or the requested version has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        return ExitCodes.SUCCESS;
    }

    public static async Task<int> DefinitionAsync(
        IExtendedConsole console,
        ISchemasApiClient api,
        ICommandContext context,
        string annotationKey)
    {
        try
        {
            var data = await api.GetCombinedConfigurationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey);

            console.WriteJson(data);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            console.WriteLine($"The combined schema for '{annotationKey}' has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }
        catch (ApiException e) when (e.StatusCode != (int)HttpStatusCode.Unauthorized)
        {
            return WriteApiError(console, e);
        }

        return ExitCodes.SUCCESS;
    }

    public static string Describe(SchemaLayer layer, string? annotationType, string? annotationKey)
    {
        return layer switch
        {
            SchemaLayer.Type => $"'{annotationType}'",
            SchemaLayer.Annotation => $"'{annotationKey}'",
            SchemaLayer.Descendant => $"'{annotationType}' under '{annotationKey}'",
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static void WriteForced(IExtendedConsole console, long version, bool force, bool includeVersionLine)
    {
        if (!force)
        {
            return;
        }

        if (includeVersionLine)
        {
            console.WriteLine($"Schema saved as version {version}.");
        }

        console.WriteLine("Existing configurations were not required to comply.");
    }

    // The edited document of a save that failed, in a new file, and the command that saves it without the editor. set
    // replaces what is stored then, also a schema that changed meanwhile, so the line says so; it names the project and
    // the view, as the edit may have run with -p or -v.
    private static void KeepEdit(
        IExtendedConsole console,
        IFileSystem fileSystem,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        bool force,
        JObject edited)
    {
        var target = layer switch
        {
            SchemaLayer.Type => $"type set {annotationType}",
            SchemaLayer.Annotation => $"annotation set {annotationKey}",
            SchemaLayer.Descendant => $"descendant set {annotationKey} {annotationType}",
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };

        try
        {
            var path = EditorService.CreateTempFilePath(fileSystem, EditorFilePrefix(layer, context.ViewName, annotationType, annotationKey));
            fileSystem.File.WriteAllText(path, edited.ToString(Formatting.Indented), new UTF8Encoding(false));
            console.WriteLine($"Your edit is in {path}. To save it over the current schema: sform story schema {target} -i \"{path}\" -p {context.OrganizationName}.{context.ProjectName} -v {context.ViewName}{(force ? " -f" : string.Empty)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            console.WriteImportant($"Your edit could not be kept in a file: {e.Message}");
        }
    }

    // The failing configurations of a compliance check, else the server's message and code (the message of the
    // exception is only the OpenAPI description of the status) with the exit code of the status: a refusal (403) is 44,
    // a rejected request (400, 404, 409, …) 2, and a failure of the service 3.
    private static int WriteApiError(IExtendedConsole console, ApiException exception)
    {
        return SchemaValidationConsole.WriteWriteError(console, exception);
    }

    private static Task<ConfigurationSchema> GetCurrentAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey)
    {
        return layer switch
        {
            SchemaLayer.Type => api.GetConfigurationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!),
            SchemaLayer.Annotation => api.GetAnnotationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!),
            SchemaLayer.Descendant => api.GetDescendantTypeSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<ConfigurationSchema> GetVersionAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int version)
    {
        return layer switch
        {
            SchemaLayer.Type => api.GetSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!,
                version),
            SchemaLayer.Annotation => api.GetAnnotationSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                version),
            SchemaLayer.Descendant => api.GetDescendantTypeSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!,
                version),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<VersionRestoreResult> RestoreVersionAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int version,
        bool force)
    {
        return layer switch
        {
            SchemaLayer.Type => api.RestoreSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!,
                version,
                force),
            SchemaLayer.Annotation => api.RestoreAnnotationSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                version,
                force),
            SchemaLayer.Descendant => api.RestoreDescendantTypeSchemaVersionAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!,
                version,
                force),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<ConfigurationSchema> SetCurrentAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        bool force,
        object body)
    {
        return layer switch
        {
            SchemaLayer.Type => api.SetConfigurationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!,
                force,
                body),
            SchemaLayer.Annotation => api.SetAnnotationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                force,
                body),
            SchemaLayer.Descendant => api.SetDescendantTypeSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!,
                force,
                body),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task DeleteCurrentAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey)
    {
        return layer switch
        {
            SchemaLayer.Type => api.DeleteConfigurationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!),
            SchemaLayer.Annotation => api.DeleteAnnotationSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!),
            SchemaLayer.Descendant => api.DeleteDescendantTypeSchemaAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<ICollection<ConfigurationVersion>> GetVersionsAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey)
    {
        return layer switch
        {
            SchemaLayer.Type => api.GetSchemaVersionsAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!),
            SchemaLayer.Annotation => api.GetAnnotationSchemaVersionsAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!),
            SchemaLayer.Descendant => api.GetDescendantTypeSchemaVersionsAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<DiffResult> DiffVersionAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int version,
        string? format)
    {
        return layer switch
        {
            SchemaLayer.Type => api.GetSchemaVersionDiffAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!,
                version,
                format),
            SchemaLayer.Annotation => api.GetAnnotationSchemaVersionDiffAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                version,
                format),
            SchemaLayer.Descendant => api.GetDescendantTypeSchemaVersionDiffAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!,
                version,
                format),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static Task<DiffResult> DiffCustomAsync(
        ISchemasApiClient api,
        ICommandContext context,
        SchemaLayer layer,
        string? annotationType,
        string? annotationKey,
        int version,
        int versionFrom,
        string? format)
    {
        return layer switch
        {
            SchemaLayer.Type => api.GetSchemaVersionDiffCustomAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationType!,
                version,
                versionFrom,
                format),
            SchemaLayer.Annotation => api.GetAnnotationSchemaVersionDiffCustomAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                version,
                versionFrom,
                format),
            SchemaLayer.Descendant => api.GetDescendantTypeSchemaVersionDiffCustomAsync(
                context.OrganizationName,
                context.ProjectName,
                context.ViewName,
                annotationKey!,
                annotationType!,
                version,
                versionFrom,
                format),
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static string EditorFilePrefix(SchemaLayer layer, string view, string? annotationType, string? annotationKey)
    {
        return layer switch
        {
            SchemaLayer.Type => $"schema-type-{view}-{annotationType}",
            SchemaLayer.Annotation => $"schema-annotation-{view}-{annotationKey}",
            SchemaLayer.Descendant => $"schema-descendant-{view}-{annotationType}-{annotationKey}",
            _ => throw new ArgumentOutOfRangeException(nameof(layer)),
        };
    }

    private static JObject ToJObject(object? content)
    {
        return content switch
        {
            null => new JObject(),
            JObject jObject => jObject,
            _ => JObject.FromObject(content),
        };
    }
}
