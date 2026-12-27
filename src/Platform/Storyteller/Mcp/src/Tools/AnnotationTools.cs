using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.Tools;

[McpServerToolType]
public sealed partial class AnnotationTools(Sdk.IAnnotationsApiClient annotations)
{
    public const int MaxKeys = 100;

    private const string NameRule =
        "A new name (of a responsibility, subject, context or unit that does not exist yet) has 1 to 50 letters, "
        + "numbers, dashes or underscores; existing names are used as they are.";

    // How many times set_annotation patches and creates when its create finds the key created meanwhile.
    private const int MaxWriteRounds = 3;

    // The 404s of a patch that take the create path: the key does not exist, or it is deleted.
    private const string AnnotationNotFoundCode = "AnnotationNotFound";
    private const string AnnotationDeletedCode = "AnnotationDeleted";

    private const string DeletedRule =
        "Before a create, the keys and their ancestors are looked up among the deleted annotations; when one is deleted "
        + "the call is refused with the list, because a create would re-create it empty and leave its other descendants "
        + "deleted: restore_annotations restores it, recreateDeleted: true re-creates it.";

    // The longest pattern the API's name queries take (NameQuery.PatternMaxLength of Backend.Core).
    private const int NameQueryMaxLength = 256;

    // The API's ErrorCode for a name query it refuses (or a continuation token that is not of the query).
    private const string InvalidQueryCode = "InvalidQuery";

    private static readonly string[] DescendantKinds = ["usages", "contexts", "executions", "units", "units-of-execution", "all"];

    // The filters of find_annotations each type takes, and the name query of its typed list each is sent as.
    private static readonly Dictionary<string, (string Filter, string Query)[]> FindFilters = new(StringComparer.Ordinal)
    {
        [AnnotationTypeCodes.Responsibility] = [("responsibility", "nameQuery")],
        [AnnotationTypeCodes.Subject] = [("subject", "nameQuery")],
        [AnnotationTypeCodes.Unit] = [("responsibility", "responsibilityNameQuery")],
        [AnnotationTypeCodes.Usage] = [("subject", "subjectNameQuery"), ("responsibility", "responsibilityNameQuery")],
        [AnnotationTypeCodes.Context] = [("subject", "subjectNameQuery"), ("context", "nameQuery")],
        [AnnotationTypeCodes.Execution] = [("subject", "subjectNameQuery"), ("responsibility", "responsibilityNameQuery"), ("context", "contextNameQuery")],
        [AnnotationTypeCodes.UnitOfExecution] =
        [
            ("subject", "subjectNameQuery"), ("responsibility", "responsibilityNameQuery"), ("context", "contextNameQuery"), ("unit", "unitNameQuery"),
        ],
    };

    // The fields clearFields takes and their members in the editable document of a patch.
    private static readonly (string Field, string Member)[] ClearableFields =
    [
        ("title", nameof(Sdk.Annotation.Title)),
        ("description", nameof(Sdk.Annotation.Description)),
        ("documentationLink", nameof(Sdk.Annotation.DocumentationLink)),
        ("labels", nameof(Sdk.Annotation.Labels)),
        ("values", nameof(Sdk.Annotation.Values)),
        ("isDisabled", nameof(Sdk.Annotation.IsDisabled)),
        ("validFrom", nameof(Sdk.Annotation.ValidFrom)),
        ("expiresAt", nameof(Sdk.Annotation.ExpiresAt)),
        ("timeZone", nameof(Sdk.Annotation.TimeZone)),
    ];

    [McpServerTool(Name = "list_annotations", Title = "List annotations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the annotations of a view, a page at a time; only active ones unless includeInactive or includeDeleted "
        + "adds the others. " + ManagementText.CompactItems + " " + ManagementText.Paged + " Needs the Reader role.")]
    public async Task<CallToolResult> ListAnnotations(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description(ManagementText.IncludeInactive)] bool includeInactive = false,
        [Description(ManagementText.IncludeDeleted)] bool includeDeleted = false,
        [Description(ToolText.Limit)] int? limit = null,
        [Description(ToolText.ContinuationToken)] string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        var page = await ApiPageReader.ReadAsync(continuationToken, limit, async token =>
        {
            var response = await annotations.GetAnnotationsAsync(organization, project, view, token, Flag(includeInactive), Flag(includeDeleted), cancellationToken);
            return (Items(response.Annotations), response.ContinuationToken);
        });

        return Summaries(page);
    }

    [McpServerTool(Name = "get_annotation", Title = "Get an annotation", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns one whole annotation: title, description, documentation link, labels, values, validity window "
        + "(ValidFrom, ExpiresAt, TimeZone), IsDisabled, for units UnitType and UnitDefinition, the keys of its ancestors "
        + "and the Created and Modified stamps, with its Status computed now (Active, Disabled, Scheduled or Expired). "
        + "Inactive annotations are returned too; a deleted one only with includeDeleted. Needs the Reader role.")]
    public async Task<CallToolResult> GetAnnotation(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationKey)] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("Also a soft-deleted annotation, with its Deletion. Default false.")] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key).ToString();
        var annotation = await annotations.GetAnnotationAsync(organization, project, view, annotationKey, true, Flag(includeDeleted), cancellationToken);
        var result = (JObject)ToolResults.ToToken(annotation).DeepClone();
        result["Status"] = AnnotationStatusExtensions.GetStatus(annotation.IsDisabled, annotation.ValidFrom, annotation.ExpiresAt, DateTimeOffset.UtcNow).ToString();
        return ToolResults.Json(result);
    }

    [McpServerTool(Name = "find_annotations", Title = "Find annotations by name", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Finds annotations of one type by the names in their keys. The filters each type takes: rst responsibility; "
        + "sbt subject; unt responsibility; usg subject and responsibility; cnt subject and context; exe subject, "
        + "responsibility and context; uxe subject, responsibility, context and unit. The API matches them (its name "
        + "queries). A filter is an exact name, compared ignoring case, or a .NET regular expression when it starts "
        + "with ^ or ends with $ (case-sensitive; (?i) ignores case) of at most 256 characters, run on the "
        + "non-backtracking engine: no backreferences, lookarounds, atomic groups or conditionals; a pattern the API "
        + "refuses or that takes too long to match is an input error. The API filters every page it reads, so a page "
        + "can be short or empty and still have a continuation token. Without filters it lists every annotation of the "
        + "type. Only active ones unless includeInactive or includeDeleted adds the others. "
        + ManagementText.CompactItems + " " + ManagementText.Paged + " Needs the Reader role.")]
    public async Task<CallToolResult> FindAnnotations(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationType)] string annotationType,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("The responsibility name, or a pattern (^... or ...$).")] string? responsibility = null,
        [Description("The subject name, or a pattern (^... or ...$).")] string? subject = null,
        [Description("The context name, or a pattern (^... or ...$).")] string? context = null,
        [Description("The unit name, or a pattern (^... or ...$); units of execution only.")] string? unit = null,
        [Description(ManagementText.IncludeInactive)] bool includeInactive = false,
        [Description(ManagementText.IncludeDeleted)] bool includeDeleted = false,
        [Description(ToolText.Limit)] int? limit = null,
        [Description(ToolText.ContinuationToken)] string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        var type = TypeCodes.Parse(annotationType);
        var allowed = FindFilters[type];
        var given = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["responsibility"] = responsibility,
            ["subject"] = subject,
            ["context"] = context,
            ["unit"] = unit,
        };

        var refused = given
            .Where(filter => !string.IsNullOrWhiteSpace(filter.Value) && !allowed.Any(candidate => candidate.Filter == filter.Key))
            .Select(filter => filter.Key)
            .ToList();

        if (refused.Count > 0)
        {
            throw new ToolInputException(
                $"annotationType {type} takes the filters {string.Join(" and ", allowed.Select(candidate => candidate.Filter))}, not {string.Join(" and ", refused)}.");
        }

        var responsibilityQuery = ToNameQuery(responsibility, nameof(responsibility));
        var subjectQuery = ToNameQuery(subject, nameof(subject));
        var contextQuery = ToNameQuery(context, nameof(context));
        var unitQuery = ToNameQuery(unit, nameof(unit));
        var sent = allowed.Where(candidate => !string.IsNullOrWhiteSpace(given[candidate.Filter])).ToList();
        var (inactive, deleted) = (Flag(includeInactive), Flag(includeDeleted));

        // The filters are the name queries of the typed routes, so the API sends only the matches. The API's exact
        // query compares case-sensitively, so an exact name of this tool, which ignores case, goes as an escaped,
        // anchored pattern that turns on (?i); the API runs every pattern on its non-backtracking engine, with its own
        // rules and limits, and only an exact query would narrow its read to a partition. A filtered page can be short
        // or empty and still have a continuation token. The host cursor's offset indexes the filtered page, and a
        // re-read of the same API page with the same queries gives the same matches, so the cursor stays in place.
        Func<string?, Task<(IReadOnlyList<Sdk.Annotation> Items, string? Next)>> read = type switch
        {
            AnnotationTypeCodes.Responsibility => async token =>
            {
                var response = await annotations.GetResponsibilitiesAsync(
                    organization,
                    project,
                    view,
                    nameQuery: responsibilityQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            AnnotationTypeCodes.Subject => async token =>
            {
                var response = await annotations.GetSubjectsAsync(
                    organization,
                    project,
                    view,
                    nameQuery: subjectQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            AnnotationTypeCodes.Unit => async token =>
            {
                var response = await annotations.GetUnitsAsync(
                    organization,
                    project,
                    view,
                    responsibilityNameQuery: responsibilityQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            AnnotationTypeCodes.Usage => async token =>
            {
                var response = await annotations.GetUsagesAsync(
                    organization,
                    project,
                    view,
                    responsibilityNameQuery: responsibilityQuery,
                    subjectNameQuery: subjectQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            AnnotationTypeCodes.Context => async token =>
            {
                var response = await annotations.GetContextsAsync(
                    organization,
                    project,
                    view,
                    subjectNameQuery: subjectQuery,
                    nameQuery: contextQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            AnnotationTypeCodes.Execution => async token =>
            {
                var response = await annotations.GetExecutionsAsync(
                    organization,
                    project,
                    view,
                    responsibilityNameQuery: responsibilityQuery,
                    subjectNameQuery: subjectQuery,
                    contextNameQuery: contextQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
            _ => async token =>
            {
                var response = await annotations.GetUnitsOfExecutionAsync(
                    organization,
                    project,
                    view,
                    responsibilityNameQuery: responsibilityQuery,
                    unitNameQuery: unitQuery,
                    subjectNameQuery: subjectQuery,
                    contextNameQuery: contextQuery,
                    continuationToken: token,
                    includeInactive: inactive,
                    includeDeleted: deleted,
                    cancellationToken: cancellationToken);
                return (Items(response.Annotations), response.ContinuationToken);
            },
        };

        // Every page read, so a pattern that runs into the API's timeout or budget on a later page is an input error too.
        var page = await ApiPageReader.ReadAsync(continuationToken, limit, async token =>
        {
            try
            {
                return await read(token);
            }
            catch (Sdk.ApiException<Sdk.ErrorResponse> exception) when (IsInvalidQuery(exception))
            {
                throw new ToolInputException(InvalidQueryMessage(exception.Result, sent));
            }
        });

        return Summaries(page);
    }

    [McpServerTool(Name = "list_descendants", Title = "List descendants of an annotation", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the descendants of an annotation along the inheritance graph. descendants is usages, contexts, executions, "
        + "units, units-of-execution or all (default): a responsibility has every kind but contexts, a subject every "
        + "kind but units, a usage or a context executions and units of execution, a unit or an execution units of "
        + "execution, a unit of execution none. Only active ones unless includeInactive or includeDeleted adds the "
        + "others. " + ManagementText.CompactItems + " " + ManagementText.Paged + " Needs the Reader role.")]
    public async Task<CallToolResult> ListDescendants(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationKey)] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("usages, contexts, executions, units, units-of-execution or all (default).")] string descendants = "all",
        [Description(ManagementText.IncludeInactive)] bool includeInactive = false,
        [Description(ManagementText.IncludeDeleted)] bool includeDeleted = false,
        [Description(ToolText.Limit)] int? limit = null,
        [Description(ToolText.ContinuationToken)] string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key).ToString();
        var kind = descendants?.Trim().ToLowerInvariant() ?? string.Empty;

        if (!DescendantKinds.Contains(kind))
        {
            throw new ToolInputException($"'descendants' is one of {string.Join(", ", DescendantKinds)} ('{descendants}').");
        }

        var page = await ApiPageReader.ReadAsync(continuationToken, limit, async token =>
        {
            var response = await annotations.GetDescendantsAsync(organization, project, view, annotationKey, kind, token, Flag(includeInactive), Flag(includeDeleted), cancellationToken);
            return (Items(response.Annotations), response.ContinuationToken);
        });

        return Summaries(page);
    }

    [McpServerTool(Name = "set_annotation", Title = "Create or update an annotation", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Creates or updates one annotation. An update changes only the given fields, merged on the server, so concurrent "
        + "changes of other fields are kept: the fields left out keep their stored values, clearFields removes fields, and "
        + "labels and values replace their whole sets; annotation fields keep no versions and there is no rollback: "
        + "get_annotation_history shows earlier fields, labels and simple values for a manual restore, but only flags a changed "
        + "description, so a replaced description is lost. On a create the body is built from the key (its type, name and "
        + "the keys and names of its ancestors): " + NameRule + " A unit needs unitType and "
        + "unitDefinition. Missing ancestors are created by the API with the validity window, time zone, disabled flag "
        + "and labels of this annotation (a unit created that way gets UnitType \"event\" and UnitDefinition "
        + "\"unknown\"). " + DeletedRule + " Needs the Contributor role. Returns the stored annotation.")]
    public async Task<CallToolResult> SetAnnotation(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationKey)] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("The title, at most 200 characters.")] string? title = null,
        [Description("The description, at most 10,000 characters.")] string? description = null,
        [Description("An absolute http or https URL of the documentation, at most 2048 characters.")] string? documentationLink = null,
        [Description("The labels; replaces the stored labels.")] string[]? labels = null,
        [Description("The values, a JSON object of names and values; replaces the whole stored set.")] JsonElement? values = null,
        [Description("Whether the annotation is disabled (not in effect).")] bool? isDisabled = null,
        [Description("When it comes into effect: an ISO 8601 date and time with an offset, for example 2026-11-01T00:00:00Z.")] string? validFrom = null,
        [Description("When it stops being in effect: an ISO 8601 date and time with an offset, for example 2027-01-01T00:00:00+01:00.")] string? expiresAt = null,
        [Description("The IANA time zone in which validFrom and expiresAt are shown and entered, for example Europe/Prague.")] string? timeZone = null,
        [Description("Units only, required on create: the kind of the unit, for example time, message, file or event.")] string? unitType = null,
        [Description("Units only, required on create: its definition, for example a CRON expression or a message template.")] string? unitDefinition = null,
        [Description("Fields to remove: title, description, documentationLink, labels, values, isDisabled, validFrom, expiresAt or timeZone.")] string[]? clearFields = null,
        [Description(ManagementText.RecreateDeleted)] bool recreateDeleted = false,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key);
        var keyText = annotationKey.ToString();
        var isUnit = annotationKey.Type == AnnotationType.Unit;

        if (!isUnit && (unitType is not null || unitDefinition is not null))
        {
            throw new ToolInputException($"unitType and unitDefinition belong to units (unt.{{responsibility}}.{{unit}}), not to '{keyText}'.");
        }

        var given = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = title is not null,
            ["description"] = description is not null,
            ["documentationLink"] = documentationLink is not null,
            ["labels"] = labels is not null,
            ["values"] = IsGiven(values),
            ["isDisabled"] = isDisabled is not null,
            ["validFrom"] = validFrom is not null,
            ["expiresAt"] = expiresAt is not null,
            ["timeZone"] = timeZone is not null,
        };
        var cleared = ParseClearFields(clearFields, given);
        var newValues = IsGiven(values) ? ToolArguments.ToObject(values.GetValueOrDefault(), "values") : null;
        var newValidFrom = ParseInstant(validFrom, nameof(validFrom));
        var newExpiresAt = ParseInstant(expiresAt, nameof(expiresAt));

        // An update is one JSON Patch of the given fields, merged on the server against the stored annotation, so a
        // concurrent change of another field is kept; labels and values replace their whole set, a cleared field is null.
        var patch = new Sdk.AnnotationJsonPatch();
        SetGiven(patch, nameof(Sdk.Annotation.Title), title);
        SetGiven(patch, nameof(Sdk.Annotation.Description), description);
        SetGiven(patch, nameof(Sdk.Annotation.DocumentationLink), documentationLink);
        SetGiven(patch, nameof(Sdk.Annotation.Labels), labels);
        SetGiven(patch, nameof(Sdk.Annotation.Values), newValues);
        SetGiven(patch, nameof(Sdk.Annotation.IsDisabled), isDisabled);
        SetGiven(patch, nameof(Sdk.Annotation.ValidFrom), newValidFrom);
        SetGiven(patch, nameof(Sdk.Annotation.ExpiresAt), newExpiresAt);
        SetGiven(patch, nameof(Sdk.Annotation.TimeZone), timeZone);
        SetGiven(patch, nameof(Sdk.Unit.UnitType), unitType);
        SetGiven(patch, nameof(Sdk.Unit.UnitDefinition), unitDefinition);

        foreach (var member in cleared)
        {
            patch.Clear(member);
        }

        // A patch never creates: a missing or deleted key is written whole, only while it still does not exist
        // (If-None-Match: *); a key created meanwhile is patched in the next round.
        for (var round = 1; ; round++)
        {
            try
            {
                var patched = await annotations.PatchAnnotationVersionedAsync(organization, project, view, keyText, patch.ToJson(), cancellationToken: cancellationToken);
                return ToolResults.Json(patched.Result);
            }
            catch (Sdk.ApiException exception) when (IsMissing(exception))
            {
                // created below
            }

            await EnsureCreatableAsync(organization, project, view, annotationKey, unitType, unitDefinition, recreateDeleted, cancellationToken);

            var body = AnnotationBodies.Create(annotationKey, project, view);
            body.Title = title ?? body.Title;
            body.Description = description ?? body.Description;
            body.DocumentationLink = documentationLink ?? body.DocumentationLink;
            body.Labels = labels is null ? body.Labels : [.. labels];
            body.Values = newValues is null ? body.Values : ToValues(newValues);
            body.IsDisabled = isDisabled ?? body.IsDisabled;
            body.ValidFrom = newValidFrom ?? body.ValidFrom;
            body.ExpiresAt = newExpiresAt ?? body.ExpiresAt;
            body.TimeZone = timeZone ?? body.TimeZone;

            if (body is Sdk.Unit unitBody)
            {
                unitBody.UnitType = unitType ?? unitBody.UnitType;
                unitBody.UnitDefinition = unitDefinition ?? unitBody.UnitDefinition;
            }

            try
            {
                return ToolResults.Json(await annotations.SetAnnotationAsync(organization, project, view, keyText, body, if_None_Match: "*", cancellationToken: cancellationToken));
            }
            catch (Sdk.ApiException exception) when (exception.StatusCode == 412 && round < MaxWriteRounds)
            {
                // created meanwhile: patched in the next round
            }
        }
    }

    [McpServerTool(Name = "create_annotations", Title = "Create annotations", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Creates up to 100 annotations, with their missing ancestors, from keys or compact lines; keys that exist are "
        + "skipped. A compact line has no type code: subject (sbt), subject.responsibility (usg), "
        + "subject.responsibility.context (exe) or subject.responsibility.context.unit (uxe); a line that starts with a "
        + "type code is a key. " + NameRule + " A unit created here gets UnitType \"event\" and UnitDefinition "
        + "\"unknown\" (set_annotation changes them). " + DeletedRule + " Needs the Contributor role. Returns the created "
        + "annotations (compact, ancestors included) and Skipped, the requested keys that existed.")]
    public async Task<CallToolResult> CreateAnnotations(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description("1 to 100 annotation keys or compact lines, for example [\"northwind.invoicing.production\", \"rst.billing\"].")] string[] lines,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description(ManagementText.RecreateDeleted)] bool recreateDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (lines is null || lines.Length > MaxKeys)
        {
            throw new ToolInputException($"'lines' takes 1 to {MaxKeys} keys or compact lines.");
        }

        var keys = lines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(CompactAnnotationLines.ToKey)
            .DistinctBy(key => key.ToString(), StringComparer.Ordinal)
            .ToList();

        if (keys.Count == 0)
        {
            throw new ToolInputException($"'lines' takes 1 to {MaxKeys} keys or compact lines.");
        }

        // a key that exists is skipped by the API, so its names are not new
        await AnnotationGuards.EnsureNewNamesAsync(annotations, organization, project, view, keys, cancellationToken);

        if (!recreateDeleted)
        {
            var deleted = await AnnotationGuards.FindDeletedAsync(annotations, organization, project, view, AnnotationGuards.WithAncestors(keys), cancellationToken);
            AnnotationGuards.EnsureNoneDeleted(deleted);
        }

        var keyTexts = keys.Select(key => key.ToString()).ToList();
        var created = (await annotations.SetAnnotationsSimpleAsync(organization, project, view, keyTexts, cancellationToken))?.ToList() ?? [];
        var createdKeys = created.Select(annotation => annotation.AnnotationKey).ToHashSet(StringComparer.Ordinal);

        return ToolResults.Json(new
        {
            Created = AnnotationSummary.From(created, DateTimeOffset.UtcNow),
            Skipped = keyTexts.Where(key => !createdKeys.Contains(key)).ToList(),
        });
    }

    [McpServerTool(Name = "delete_annotation", Title = "Delete an annotation", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Soft-deletes an annotation with all its descendants (inactive ones too) and hides their configurations. They "
        + "can be restored with restore_annotations until an Administrator purges them or the retention runs out "
        + "(Deletion.PurgeAt, by default 90 days after the delete). A repeated delete returns the existing deletion. "
        + "Needs the Contributor role. Returns the Deletion (DeletionId, PurgeAt, DescendantCount) and DeletedKeys, "
        + "descendants first and the annotation last.")]
    public async Task<CallToolResult> DeleteAnnotation(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationKey)] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key).ToString();
        return ToolResults.Json(await annotations.DeleteAnnotationAsync(organization, project, view, annotationKey, cancellationToken));
    }

    [McpServerTool(Name = "list_deleted_annotations", Title = "List deleted annotations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists deleted annotations, newest deletion first, each with its Deletion: DeletionId, RootKey, DeletedAt, "
        + "DeletedBy, IsRoot, DescendantCount on a root, and PurgeAt (when it is purged automatically). By default only "
        + "the roots of deletions (the keys a delete was asked for); roots false lists every deleted annotation. With "
        + "deletionId it lists every annotation that one delete removed, unless roots is true. "
        + ManagementText.CompactItems + " " + ManagementText.Paged + " Needs the Reader role.")]
    public async Task<CallToolResult> ListDeletedAnnotations(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("Only the roots of deletions: default true, or false with deletionId; false lists every deleted annotation.")] bool? roots = null,
        [Description("Only what one delete removed: the DeletionId of a Deletion.")] string? deletionId = null,
        [Description(ToolText.Limit)] int? limit = null,
        [Description(ToolText.ContinuationToken)] string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        var deletion = string.IsNullOrWhiteSpace(deletionId) ? null : deletionId.Trim();

        // The API's default (roots only) applies next to a deletionId too and would leave out what that delete removed
        // below its root, so a deletionId alone lists every annotation of the deletion.
        var rootsOnly = roots ?? deletion is null;
        var page = await ApiPageReader.ReadAsync(continuationToken, limit, async token =>
        {
            var response = await annotations.GetDeletedAnnotationsAsync(organization, project, view, rootsOnly ? null : false, deletion, token, cancellationToken);
            return (Items(response.Annotations), response.ContinuationToken);
        });

        return Summaries(page);
    }

    [McpServerTool(Name = "restore_annotations", Title = "Restore deleted annotations", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Restores up to 100 deleted annotations, ancestors first: deleted ancestors are restored alone and missing ones "
        + "created; with descendants (default true) also everything the key's deletion removed below it, while "
        + "descendants deleted by an earlier, separate delete stay deleted. A key that fails does not stop the others: "
        + "the call can succeed partly, and Failed lists the keys with their error code and message. Needs the "
        + "Contributor role. Returns the restored and created annotations (compact), CreatedKeys and Failed.")]
    public async Task<CallToolResult> RestoreAnnotations(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description("1 to 100 keys of deleted annotations (list_deleted_annotations).")] string[] keys,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        [Description("Also restore what each key's deletion removed below it. Default true.")] bool descendants = true,
        CancellationToken cancellationToken = default)
    {
        if (keys is null || keys.Length is 0 or > MaxKeys)
        {
            throw new ToolInputException($"'keys' takes 1 to {MaxKeys} annotation keys.");
        }

        var keyTexts = keys.Select(key => AnnotationKeys.Parse(key, "keys").ToString()).Distinct(StringComparer.Ordinal).ToList();
        var result = await annotations.RestoreAnnotationsAsync(organization, project, view, new Sdk.AnnotationRestoreRequest { Keys = keyTexts, Descendants = descendants }, cancellationToken);

        return ToolResults.Json(new
        {
            Annotations = AnnotationSummary.From(result.Annotations ?? [], DateTimeOffset.UtcNow),
            result.CreatedKeys,
            result.Failed,
        });
    }

    [McpServerTool(Name = "purge_annotation", Title = "Delete an annotation permanently", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Deletes a deleted annotation permanently, with its deleted descendants, their configurations (the content stays "
        + "in the configuration versions until they expire) and their history; it cannot be undone. The annotation must "
        + "be deleted first (delete_annotation): an active key answers 409 AnnotationNotDeleted. Needs the Administrator "
        + "role; machines are refused. Returns PurgedKeys, descendants first.")]
    public async Task<CallToolResult> PurgeAnnotation(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description("The key of a deleted annotation (list_deleted_annotations).")] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key).ToString();
        return ToolResults.Json(await annotations.PurgeAnnotationAsync(organization, project, view, annotationKey, cancellationToken));
    }

    [McpServerTool(Name = "get_annotation_history", Title = "Get the history of an annotation", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns what happened with an active or deleted annotation and who did it, newest first: created, updated (the "
        + "previous and new values of fields, labels and values; the description is only flagged), deleted, restored "
        + "(undeleted), re-created, and configuration changes with their version, among them ConfigurationRestored, a "
        + "previous version restored as a new one (revert_configuration), with FromVersion, the version it copied. "
        + "IsTrimmed says that the oldest entries were dropped. A purged or unknown key answers 404. Needs the Reader "
        + "role.")]
    public async Task<CallToolResult> GetAnnotationHistory(
        [Description(ToolText.Organization)] string organization,
        [Description(ToolText.Project)] string project,
        [Description(ToolText.AnnotationKey)] string key,
        [Description(ToolText.View)] string view = ToolText.DefaultView,
        CancellationToken cancellationToken = default)
    {
        var annotationKey = AnnotationKeys.Parse(key).ToString();
        return ToolResults.Json(await annotations.GetAnnotationHistoryAsync(organization, project, view, annotationKey, cancellationToken));
    }

    // Optional query flags are left out when they keep the API's default.
    private static bool? Flag(bool value)
    {
        return value ? true : null;
    }

    private static IReadOnlyList<Sdk.Annotation> Items<T>(ICollection<T>? items)
        where T : Sdk.Annotation
    {
        return items?.Cast<Sdk.Annotation>().ToList() ?? [];
    }

    private static CallToolResult Summaries(HostPage.Page<Sdk.Annotation> page)
    {
        return ToolResults.Json(new HostPage.Page<AnnotationSummary>(AnnotationSummary.From(page.Items, DateTimeOffset.UtcNow), page.ContinuationToken));
    }

    // The name query a filter of find_annotations is sent as, null without one. A pattern (^... or ...$) goes as it is,
    // for the API to check and run. An exact name goes as an escaped, anchored pattern that ignores case, because the
    // API's exact query compares ordinally. It ends with \z and not $: a dollar also matches before a newline at the end
    // of a name, and a key can hold one. % patterns are refused rather than sent as the API's contained text, which
    // compares case-sensitively and reads like SQL LIKE.
    private static string? ToNameQuery(string? value, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();

        if (text.StartsWith('%') || text.EndsWith('%'))
        {
            throw new ToolInputException($"'{parameter}' is an exact name or a regular expression that starts with ^ or ends with $; % patterns are not supported.");
        }

        if (text.StartsWith('^') || text.EndsWith('$'))
        {
            return text;
        }

        var pattern = "^(?i)" + Regex.Escape(text) + @"\z";

        // the caller gave a name, so the API's refusal of a pattern it did not write would mislead
        return pattern.Length <= NameQueryMaxLength
            ? pattern
            : throw new ToolInputException(
                $"'{parameter}' is too long for an exact name ({text.Length} characters): the API matches it, ignoring case, as a pattern of at most {NameQueryMaxLength} characters.");
    }

    // A name query (or a continuation token) the API refused: its own ErrorCode, never another 400 or a 5xx.
    private static bool IsInvalidQuery(Sdk.ApiException<Sdk.ErrorResponse> exception)
    {
        return exception.StatusCode == 400 && string.Equals(exception.Result?.ErrorCode, InvalidQueryCode, StringComparison.Ordinal);
    }

    // The API's message and hint (a 400 quotes only the pattern the caller sent), and how the filters were sent: the
    // message names the API's parameters, not the tool's.
    private static string InvalidQueryMessage(Sdk.ErrorResponse? error, IReadOnlyList<(string Filter, string Query)> sent)
    {
        var parts = new List<string>
        {
            string.IsNullOrWhiteSpace(error?.Message) ? "The API refused a name query or the continuation token (InvalidQuery)." : error.Message.Trim(),
        };

        if (!string.IsNullOrWhiteSpace(error?.Hint))
        {
            parts.Add(error.Hint.Trim());
        }

        if (sent.Count > 0)
        {
            parts.Add($"find_annotations sends {string.Join(" and ", sent.Select(filter => $"'{filter.Filter}' as {filter.Query}"))}.");
        }

        return string.Join(" ", parts);
    }

    private static bool IsGiven(JsonElement? element)
    {
        return element is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined };
    }

    private static Dictionary<string, object> ToValues(JObject values)
    {
        return values.Properties().ToDictionary(property => property.Name, property => (object)property.Value, StringComparer.Ordinal);
    }

    private static void SetGiven(Sdk.AnnotationJsonPatch patch, string member, object? value)
    {
        if (value is not null)
        {
            patch.Set(member, value);
        }
    }

    // A 404 of a patch that a create answers; a deleted key counted as missing before too, and the create path refuses
    // it unless recreateDeleted. Any other 404 is an error.
    private static bool IsMissing(Sdk.ApiException exception)
    {
        return exception.StatusCode == 404
            && ApiErrors.GetErrorCode(exception) is AnnotationNotFoundCode or AnnotationDeletedCode;
    }

    // The members to clear, in the order given.
    private static List<string> ParseClearFields(string[]? clearFields, Dictionary<string, bool> given)
    {
        var cleared = new List<string>();

        foreach (var field in clearFields ?? [])
        {
            var (name, member) = ClearableFields.FirstOrDefault(candidate => string.Equals(candidate.Field, field?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (name is null)
            {
                throw new ToolInputException($"'clearFields' names fields among {string.Join(", ", ClearableFields.Select(candidate => candidate.Field))} ('{field}').");
            }

            if (given[name])
            {
                throw new ToolInputException($"'{name}' is both given and in clearFields.");
            }

            if (!cleared.Contains(member, StringComparer.Ordinal))
            {
                cleared.Add(member);
            }
        }

        return cleared;
    }

    // An instant needs its offset: without one the host's time zone would decide it.
    private static DateTimeOffset? ParseInstant(string? text, string parameter)
    {
        if (text is null)
        {
            return null;
        }

        var value = text.Trim();

        return InstantPattern().IsMatch(value) && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant)
            ? instant
            : throw new ToolInputException($"'{parameter}' is not an ISO 8601 date and time with an offset ('{text}'), for example 2026-11-01T00:00:00Z.");
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex InstantPattern();

    // The rules of a create: a unit has its type and definition, a new name follows the rule, and a deleted key or
    // ancestor is refused unless recreateDeleted.
    private async Task EnsureCreatableAsync(
        string organization,
        string project,
        string view,
        AnnotationKey key,
        string? unitType,
        string? unitDefinition,
        bool recreateDeleted,
        CancellationToken cancellationToken)
    {
        if (key.Type == AnnotationType.Unit && (string.IsNullOrWhiteSpace(unitType) || string.IsNullOrWhiteSpace(unitDefinition)))
        {
            throw new ToolInputException($"The new unit '{key}' needs unitType and unitDefinition.");
        }

        await AnnotationGuards.EnsureNewNamesAsync(annotations, organization, project, view, [key], cancellationToken);

        if (!recreateDeleted)
        {
            var deleted = await AnnotationGuards.FindDeletedAsync(annotations, organization, project, view, AnnotationGuards.WithAncestors([key]), cancellationToken);
            AnnotationGuards.EnsureNoneDeleted(deleted);
        }
    }
}
