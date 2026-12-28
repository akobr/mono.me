using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.ConditionalWrites;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Configuring;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

public partial class AnnotationsHttp
{
    // The patch formats of PatchAnnotation (RFC 5789 §3.1), answered with a 415.
    private const string AcceptPatchHeader = "Accept-Patch";
    private const string AcceptPatch = Definitions.ContentTypes.MergePatch + ", " + Definitions.ContentTypes.JsonPatch;

    // a member twice in a patch is ambiguous, so it is refused
    private static readonly JsonDocumentOptions PatchDocumentOptions = new() { AllowDuplicateProperties = false };

    private static readonly JsonSerializerOptions AnnotationBodyOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAnnotationService _annotations;
    private readonly IAccessService _access;
    private readonly TimeProvider _timeProvider;
    private readonly JsonSerializerOptions _bodyJsonOptions;
    private readonly ILogger<AnnotationsHttp> _logger;

    public AnnotationsHttp(
        IAnnotationService annotations,
        IAccessService access,
        TimeProvider timeProvider,
        IOptions<JsonOptions> jsonOptions,
        ILogger<AnnotationsHttp> logger)
    {
        _annotations = annotations;
        _access = access;
        _timeProvider = timeProvider;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
        _logger = logger;
    }

    [Function(nameof(GetAnnotations))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetAnnotations, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse), Description = "The list of annotations.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAnnotations(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Annotations)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var dataRequest = new AnnotationsRequest
        {
            Types = new[]
            {
                AnnotationType.Responsibility,
                AnnotationType.Subject,
                AnnotationType.Usage,
                AnnotationType.Context,
                AnnotationType.Execution,
                AnnotationType.Unit,
                AnnotationType.UnitOfExecution,
            },
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        var result = new OkObjectResult(response);
        return result;
    }

    [Function(nameof(GetAnnotation))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetAnnotation, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Key)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Annotation), CustomHeaderType = typeof(AnnotationResponseHeaders), Description = "The requested annotation, with the ETag of its version (none for a deleted one read with includeDeleted).")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The requested annotation doesn't exist or is deleted, or it is not active and includeInactive is not set (ErrorCode AnnotationInactive).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAnnotation(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Annotation)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        string key,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToAnnotationAsync(_access, organization, project, key, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (!AnnotationKey.TryParse(key, out var annotationKey))
        {
            return InvalidKey(key);
        }

        var fullKey = FullKey.Create(annotationKey, organization, project, view);

        // the marker of the item the body comes from; a deleted annotation is read apart and gets no ETag
        var read = await _annotations.GetAnnotationWithMarkerAsync(fullKey);
        var annotation = read?.Value;
        var marker = annotation is null ? null : read!.Marker;

        if (annotation is null && includeDeleted)
        {
            annotation = await _annotations.GetDeletedAnnotationAsync(fullKey);
        }

        if (annotation is null)
        {
            return new NotFoundResult();
        }

        // the same rule as the lists: an inactive annotation is read only on request, and the error code tells it
        // from a missing one
        var status = annotation.GetStatus(_timeProvider.GetUtcNow());

        if (!includeInactive && status != AnnotationStatus.Active)
        {
            return new NotFoundObjectResult(new ErrorResponse($"The annotation '{key}' is {status.ToString().ToLowerInvariant()}; read it with includeInactive=true.")
            {
                ErrorCode = ErrorCodes.AnnotationInactive,
            });
        }

        SetEntityTag(request, marker);
        return new OkObjectResult(annotation);
    }

    // The kinds of descendants and their types. The route takes only these values (Definitions.Routes.Constraints.Descendants);
    // RouteDispatchTests checks that both lists are the same.
    internal static readonly IReadOnlyDictionary<string, AnnotationType[]> DescendantTypes = new Dictionary<string, AnnotationType[]>(StringComparer.Ordinal)
    {
        ["usages"] = [AnnotationType.Usage],
        ["contexts"] = [AnnotationType.Context],
        ["executions"] = [AnnotationType.Execution],
        ["units"] = [AnnotationType.Unit],
        ["units-of-execution"] = [AnnotationType.UnitOfExecution],
        ["all"] = [AnnotationType.Unit, AnnotationType.Usage, AnnotationType.Context, AnnotationType.Execution, AnnotationType.UnitOfExecution],
    };

    [Function(nameof(GetDescendants))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetDescendants, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Key)]
    [OpenApiParameter(Definitions.Parameters.Descendants, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The type of descendants to retrieve, possible value is: usages, contexts, executions, units, units-of-execution, or all.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse), Description = "The list of descendant annotations.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetDescendants(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Descendants)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        string key,
        string descendants = "all",
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToAnnotationAsync(_access, organization, project, key, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (!AnnotationKey.TryParse(key, out var annotationKey))
        {
            return InvalidKey(key);
        }

        switch (annotationKey.Type)
        {
            case AnnotationType.Responsibility:
            {
                if (descendants == "contexts")
                {
                    return new BadRequestObjectResult(new ErrorResponse("A responsibility has no contexts as descendants."));
                }

                break;
            }

            case AnnotationType.Unit:
            {
                if (descendants != "units-of-execution" && descendants != "all")
                {
                    return new BadRequestObjectResult(new ErrorResponse("An unit has only units-of-execution as descendants."));
                }

                break;
            }

            case AnnotationType.Subject:
            {
                if (descendants == "units")
                {
                    return new BadRequestObjectResult(new ErrorResponse("A subject has no units as descendants."));
                }

                break;
            }

            case AnnotationType.Usage:
            case AnnotationType.Context:
            {
                if (descendants != "executions" && descendants != "units-of-execution" && descendants != "all")
                {
                    return new BadRequestObjectResult(new ErrorResponse("An usage has only executions or units-of-execution as descendants."));
                }

                break;
            }

            case AnnotationType.Execution:
            {
                if (descendants != "units-of-execution" && descendants != "all")
                {
                    return new BadRequestObjectResult(new ErrorResponse("An execution has only units-of-execution as descendants."));
                }

                break;
            }

            case AnnotationType.UnitOfExecution:
                return new BadRequestObjectResult(new ErrorResponse("An unit of execution has no descendants."));

            default:
                return InvalidKey(key);
        }

        if (!DescendantTypes.TryGetValue(descendants, out var types))
        {
            return new BadRequestObjectResult(new ErrorResponse("Invalid type of descendants, allowed types are: usages, contexts, executions, units, units-of-execution, or all."));
        }

        // the descendants in the inheritance graph: the service finds their partitions and key prefixes
        var dataRequest = new AnnotationsRequest
        {
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
            Types = types,
            DescendantsOf = annotationKey,
        };

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response);
    }

    [Function(nameof(SetAnnotation))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.SetAnnotation, Definitions.Tags.Annotations, Description = "Creates the annotation (with its missing ancestors), updates it when it is active, or re-creates it when it is deleted (a deleted ancestor is re-created too). The body replaces the editable content: what it does not hold is cleared (PatchAnnotation changes single members). The body must carry the type-specific members (SubjectKey, ResponsibilityKey, UnitType, ...); the server-owned members (Created, Modified, Deletion, the relation arrays) are ignored. If-Match writes only the version of an earlier read and never re-creates; If-None-Match: * only creates.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Key)]
    [OpenApiParameter(Definitions.Parameters.IfMatch, In = ParameterLocation.Header, Required = false, Type = typeof(string), Description = Definitions.Descriptions.IfMatchAnnotation)]
    [OpenApiParameter(Definitions.Parameters.IfNoneMatch, In = ParameterLocation.Header, Required = false, Type = typeof(string), Description = Definitions.Descriptions.IfNoneMatchAnnotation)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Annotation), Required = true, Description = "The annotation to create or update.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Annotation), CustomHeaderType = typeof(AnnotationResponseHeaders), Description = "The stored annotation, with the ETag of its new version (POST; a PUT answers none, as its body is normalized).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConcurrentChangeOrDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.PreconditionFailed, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseAnnotationPreconditionFailed)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> SetAnnotation(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Definitions.Methods.Put, Route = Definitions.Routes.Annotations.V1.Annotation)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        string key)
    {
        await request.CheckAccessToAnnotationAsync(_access, organization, project, key, AccountRole.Contributor, MachineScope.AnnotationWrite);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (!WriteConditions.TryRead(request, out var condition, out var conditionError))
        {
            return conditionError!;
        }

        // The body is read once, into the runtime type of its AnnotationType: the type-specific members
        // (SubjectKey, UnitType, ...) are required there, so a body without them is rejected instead of stored. Its
        // bytes are parsed as they came, so a body that is not UTF-8 is a 400 rather than replacement characters.
        Annotation annotation;
        using var body = new MemoryStream();

        if (!await request.TryCopyBodyAsync(body, RequestBodyLimits.Annotation, request.FunctionContext.CancellationToken))
        {
            return RequestBodyExtensions.BodyTooLarge(RequestBodyLimits.Annotation);
        }

        try
        {
            using var document = JsonDocument.Parse(body.WithoutByteOrderMark());

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new BadRequestObjectResult(new ErrorResponse("No annotation object in body."));
            }

            if (!document.RootElement.TryGetProperty(nameof(Annotation.AnnotationType), out var typeElement)
                || !Enum.TryParse(typeElement.ToString(), ignoreCase: true, out AnnotationType type)
                || !Enum.IsDefined(type))
            {
                return new BadRequestObjectResult(new ErrorResponse("The annotation has no known AnnotationType."));
            }

            var deserializedObject = DeserializeBody(document.RootElement, AnnotationTypes.GetRuntimeType(type));

            if (deserializedObject is null)
            {
                return new BadRequestObjectResult(new ErrorResponse("No annotation object in body."));
            }

            annotation = (Annotation)deserializedObject;
        }
        catch (JsonException exception)
        {
            LogUnreadableMember(exception);
            return new BadRequestObjectResult(new ErrorResponse($"Invalid annotation object in body: {exception.Message}"));
        }

        if (!AnnotationKey.TryParse(key, out _))
        {
            return InvalidKey(key);
        }

        annotation = annotation with
        {
            ProjectName = project,
            ViewName = view,
            AnnotationKey = key,
        };

        try
        {
            // POST and PUT both store the annotation: a new key is created with its missing ancestors, an active one
            // is updated, and a deleted one is re-created. The server-owned members of the body are ignored. The
            // condition is checked against the annotation the write replaces.
            var stored = await _annotations.SetAnnotationAsync(organization, annotation, request.GetAuditActor(), condition);

            // RFC 9110 §9.3.4: no validator after a PUT whose body was stored transformed (normalized)
            if (!string.Equals(request.Method, Definitions.Methods.Put, StringComparison.OrdinalIgnoreCase))
            {
                SetEntityTag(request, stored.Marker);
            }

            return new OkObjectResult(stored.Annotation);
        }
        catch (StorytellerException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to set annotation.");
            return new BadRequestObjectResult(exception.ToErrorResponse());
        }
    }

    [Function(nameof(PatchAnnotation))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.PatchAnnotation, Definitions.Tags.Annotations, Description = "Changes members of the annotation, whatever its status, merged on the server against its current state, so a concurrent change of another member is kept. The body is a JSON Merge Patch (RFC 7396, application/merge-patch+json): a member left out keeps its value, null clears it, Values merge name by name (null removes a name), arrays are replaced whole; member names match case-insensitively, the members a write ignores (keys, names, relation arrays, stamps) are ignored. Or a JSON Patch (RFC 6902, application/json-patch+json) over the editable document {IsDisabled, ValidFrom, ExpiresAt, TimeZone, Title, Description, DocumentationLink, Labels, Values, UnitType, UnitDefinition}, in which Labels and Values are always present (add /Labels/- appends a label, add /Values/plan sets a value) and a test operation is a precondition. With application/json, an object is a merge patch and an array a JSON Patch. Labels keep their first occurrence, a unit keeps UnitType and UnitDefinition, and the result is validated as a full write. A patch never creates or re-creates a key; If-Match writes only the version of an earlier read. A client whose model leaves null members out (the generated AnnotationMergePatch of the .NET SDK) can set members but not clear one: a null member is not sent, so it keeps its value. To clear, send the JSON with its nulls (PatchAnnotationVersionedAsync, patchAnnotationVersioned).")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Key)]
    [OpenApiParameter(Definitions.Parameters.IfMatch, In = ParameterLocation.Header, Required = false, Type = typeof(string), Description = Definitions.Descriptions.IfMatchAnnotationPatch)]
    [OpenApiRequestBody(Definitions.ContentTypes.MergePatch, typeof(AnnotationMergePatch), Required = true, Description = "A JSON Merge Patch of the annotation (application/merge-patch+json), or a JSON Patch of its editable document (application/json-patch+json).")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Annotation), CustomHeaderType = typeof(AnnotationResponseHeaders), Description = "The stored annotation, with the ETag of its version.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is not JSON or not a patch (ErrorCode PatchInvalid), a JSON Patch operation failed or the patched annotation is not valid (ErrorCode PatchInvalid or InvalidAnnotation), or a condition header is not valid (ErrorCode InvalidPrecondition).")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The annotation does not exist (ErrorCode AnnotationNotFound) or is deleted (ErrorCode AnnotationDeleted); a patch never creates it.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConcurrentChange)]
    [OpenApiResponseWithBody(HttpStatusCode.PreconditionFailed, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseAnnotationPatchPreconditionFailed)]
    [OpenApiResponseWithBody(HttpStatusCode.UnsupportedMediaType, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is neither application/merge-patch+json, application/json-patch+json nor application/json (ErrorCode InvalidContentType); Accept-Patch lists the patch formats.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PatchAnnotation(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Patch, Route = Definitions.Routes.Annotations.V1.Annotation)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        string key)
    {
        await request.CheckAccessToAnnotationAsync(_access, organization, project, key, AccountRole.Contributor, MachineScope.AnnotationWrite);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (!AnnotationKey.TryParse(key, out var annotationKey))
        {
            return InvalidKey(key);
        }

        if (!WriteConditions.TryRead(request, out var condition, out var conditionError))
        {
            return conditionError!;
        }

        if (condition.IfNoneMatch is not null)
        {
            return new BadRequestObjectResult(new ErrorResponse("A patch never creates an annotation, so If-None-Match does not apply; create it with POST and If-None-Match: *.")
            {
                ErrorCode = ErrorCodes.InvalidPrecondition,
            });
        }

        if (!TryGetPatchFormat(request, out var format))
        {
            request.SetResponseHeader(AcceptPatchHeader, AcceptPatch);
            return new ObjectResult(new ErrorResponse($"A patch of an annotation is {Definitions.ContentTypes.MergePatch} or {Definitions.ContentTypes.JsonPatch}.")
            {
                ErrorCode = ErrorCodes.InvalidContentType,
            })
            {
                StatusCode = (int)HttpStatusCode.UnsupportedMediaType,
            };
        }

        using var body = new MemoryStream();

        if (!await request.TryCopyBodyAsync(body, RequestBodyLimits.Annotation, request.FunctionContext.CancellationToken))
        {
            return RequestBodyExtensions.BodyTooLarge(RequestBodyLimits.Annotation);
        }

        AnnotationPatch patch;

        try
        {
            patch = ReadPatch(JsonNode.Parse(body.WithoutByteOrderMark().Span, documentOptions: PatchDocumentOptions), format);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            // not JSON, a member twice, or not a patch of its format; a JsonPatchException (an invalid JSON Patch) is an
            // InvalidOperationException too
            return new BadRequestObjectResult(new ErrorResponse($"The body is not a patch of an annotation: {exception.Message}")
            {
                ErrorCode = ErrorCodes.PatchInvalid,
            });
        }

        try
        {
            var stored = await _annotations.PatchAnnotationAsync(FullKey.Create(annotationKey, organization, project, view), patch, request.GetAuditActor(), condition);
            SetEntityTag(request, stored.Marker);
            return new OkObjectResult(stored.Annotation);
        }
        catch (NotFoundException exception)
        {
            return new NotFoundObjectResult(new ErrorResponse(exception.Message)
            {
                ErrorCode = exception.ErrorCode,
                Hint = exception.ErrorCode == ErrorCodes.AnnotationDeleted
                    ? "A patch does not re-create a deleted annotation: restore it (RestoreAnnotations), or write it whole with POST."
                    : "A patch does not create an annotation: write it whole with POST.",
            });
        }
        catch (StorytellerException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }
        catch (JsonPatchException exception)
        {
            // a failed test operation answers 412, any other failed operation 400
            return ErrorResponseMapping.ToActionResult(exception);
        }
    }

    [Function(nameof(SetAnnotations))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.SetAnnotations, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(List<Annotation>), Description = "The annotations to create.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(List<Annotation>), Description = "The created annotations, with the ancestors created for them; existing keys are skipped.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConcurrentChangeOrDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenManagementAnnotationManage)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> SetAnnotations(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Annotations.V1.Annotations)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        // Each element is read as the annotation that would be stored. A list of base Annotation would drop
        // UnitType and UnitDefinition, and a body that is not JSON still names no key.
        var (elements, invalidBody) = await request.ReadJsonBodyAsync<List<JsonElement>>(_bodyJsonOptions, "a list of annotations", RequestBodyLimits.Annotations);

        // The stored key is authorized before any 400 of the body, so a caller without access gets 403 first.
        // Deserialization keeps the last duplicate member. When an element cannot be read, the same last
        // AnnotationKey is taken from the raw element, so one broken element cannot hide a key outside the restriction.
        // A body that cannot be read names no key, which the restriction of a machine lets through to the 400.
        List<Annotation>? annotations = null;
        JsonException? invalidElement = null;

        if (elements is { } body && body.All(element => element.ValueKind != JsonValueKind.Null))
        {
            try
            {
                annotations = body.Select(DeserializeAnnotationElement).ToList();
            }
            catch (JsonException exception)
            {
                LogUnreadableMember(exception);
                invalidElement = exception;
            }
        }

        var keys = annotations is not null
            ? annotations.Select(annotation => annotation.AnnotationKey)
            : (elements ?? []).Select(AnnotationKeyOf).Where(key => key is not null).Select(key => key!);
        var restriction = await request.CheckAccessToAnnotationsAsync(_access, organization, project, keys, AccountRole.Contributor, MachineScope.AnnotationWrite, MachineScope.AnnotationManage);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (elements is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The annotations are missing."));
        }

        // The projection below would dereference a null entry.
        if (elements.Any(element => element.ValueKind == JsonValueKind.Null))
        {
            return new BadRequestObjectResult(new ErrorResponse("The annotations must not contain null entries."));
        }

        if (invalidElement is not null)
        {
            return new BadRequestObjectResult(new ErrorResponse($"Invalid annotation object in body: {invalidElement.Message}"));
        }

        var annotationsToProcess = annotations!
            .Select(a => a is Unit unit
                ? (Annotation)(unit with { ProjectName = project, ViewName = view })
                : a with { ProjectName = project, ViewName = view })
            .ToList();

        if (annotationsToProcess.Count > ApiConstants.MaxInputItems)
        {
            return new BadRequestObjectResult(new ErrorResponse($"The number of annotations to create is too large, maximum allowed is {ApiConstants.MaxInputItems}."));
        }

        var createdAnnotations = await _annotations.CreateAnnotationsAsync(organization, annotationsToProcess, request.GetAuditActor());

        // The missing ancestors are created too; a machine restricted to an annotation sees only what it may address.
        if (restriction.IsRestricted)
        {
            createdAnnotations = createdAnnotations.Where(annotation => restriction.Allows(annotation.AnnotationKey)).ToList();
        }

        return new OkObjectResult(createdAnnotations);
    }

    [Function(nameof(SetAnnotationsSimple))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.SetAnnotationsSimple, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(List<string>), Description = "The keys, or compact lines, of the annotations to create.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(List<Annotation>), Description = "The created annotations, with the ancestors created for them; existing keys are skipped.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConcurrentChangeOrDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenManagementAnnotationManage)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> SetAnnotationsSimple(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Annotations.V1.AnnotationsSimple)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Contributor, MachineScope.AnnotationWrite, MachineScope.AnnotationManage);
        await request.EnsureViewActiveAsync(organization, project, view);
        var (annotations, invalidBody) = await request.ReadJsonBodyAsync<List<string>>(_bodyJsonOptions, "a list of annotation keys or lines", RequestBodyLimits.AnnotationKeys);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (annotations is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The annotations are missing."));
        }

        if (annotations.Count > ApiConstants.MaxInputItems)
        {
            return new BadRequestObjectResult(new ErrorResponse($"The number of annotations to create is too large, maximum allowed is {ApiConstants.MaxInputItems}."));
        }

        // the lines are created in the project and view of the route, the one the access check covered
        var createdAnnotations = await _annotations.CreateAnnotationsFromStringAsync(organization, project, view, annotations, request.GetAuditActor());
        return new OkObjectResult(createdAnnotations);
    }

    [Function(nameof(DeleteAnnotation))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.DeleteAnnotation, Definitions.Tags.Annotations, Description = "Deletes the annotation and all its descendants. They can be restored until an Administrator deletes them permanently or the retention runs out; a repeated delete returns the existing deletion.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Key)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationDeletionResult), Description = "The deletion and the deleted keys, descendants first and the annotation last.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The annotation doesn't exist.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConcurrentChange)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenManagementAnnotationManage)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> DeleteAnnotation(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Annotations.V1.Annotation)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        string key)
    {
        await request.CheckAccessToAnnotationAsync(_access, organization, project, key, AccountRole.Contributor, MachineScope.AnnotationWrite, MachineScope.AnnotationManage);
        await request.EnsureViewActiveAsync(organization, project, view);

        if (!AnnotationKey.TryParse(key, out var annotationKey))
        {
            return InvalidKey(key);
        }

        var fullKey = FullKey.Create(annotationKey, organization, project, view);

        try
        {
            var result = await _annotations.DeleteAnnotationAsync(fullKey, request.GetAuditActor());
            return new OkObjectResult(result);
        }
        catch (NotFoundException)
        {
            return new NotFoundResult();
        }
    }

    [Function(nameof(GetResponsibilities))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetResponsibilities, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.NameQuery, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the responsibilities.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Responsibility>), Description = "The list of responsibilities.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetResponsibilities(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Responsibilities)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? nameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Responsibility
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Responsibility>(conditions, nameQuery, nameof(nameQuery), r => r.Name) is { IsExact: true } name)
        {
            dataRequest.PartitionKey = PartitionKeys.GetResponsibility(project, name.Value);
        }

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Responsibility>());
    }

    [Function(nameof(GetSubjects))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetSubjects, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.NameQuery, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the subjects.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Subject>), Description = "The list of subjects.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetSubjects(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Subjects)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? nameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Subject
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Subject>(conditions, nameQuery, nameof(nameQuery), s => s.Name) is { IsExact: true } name)
        {
            dataRequest.PartitionKey = PartitionKeys.GetSubject(project, name.Value);
        }

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Subject>());
    }

    [Function(nameof(GetUsages))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetUsages, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter("responsibilityNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the usages by responsibility.")]
    [OpenApiParameter("subjectNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the usages by subject.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Usage>), Description = "The list of usages.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetUsages(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Usages)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? responsibilityNameQuery = null,
        [FromQuery] string? subjectNameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Usage
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Usage>(conditions, responsibilityNameQuery, nameof(responsibilityNameQuery), u => u.ResponsibilityName) is { IsExact: true } responsibility)
        {
            dataRequest.PartitionKey = PartitionKeys.GetResponsibility(project, responsibility.Value);
        }

        AddNameQuery<Usage>(conditions, subjectNameQuery, nameof(subjectNameQuery), u => u.SubjectName);

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Usage>());
    }

    [Function(nameof(GetContexts))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetContexts, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter("subjectNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the contexts by subject.")]
    [OpenApiParameter(Definitions.Parameters.NameQuery, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the contexts.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Context>), Description = "The list of contexts.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetContexts(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Contexts)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? subjectNameQuery = null,
        [FromQuery] string? nameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Context
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Context>(conditions, subjectNameQuery, nameof(subjectNameQuery), c => c.SubjectName) is { IsExact: true } subject)
        {
            dataRequest.PartitionKey = PartitionKeys.GetSubject(project, subject.Value);
        }

        AddNameQuery<Context>(conditions, nameQuery, nameof(nameQuery), c => c.Name);

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Context>());
    }

    [Function(nameof(GetExecutions))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetExecutions, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter("responsibilityNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the executions by responsibility.")]
    [OpenApiParameter("subjectNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the executions by subject.")]
    [OpenApiParameter("contextNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The name query to filter the executions by context.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Execution>), Description = "The list of executions.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetExecutions(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Executions)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? responsibilityNameQuery = null,
        [FromQuery] string? subjectNameQuery = null,
        [FromQuery] string? contextNameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Execution
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Execution>(conditions, responsibilityNameQuery, nameof(responsibilityNameQuery), e => e.ResponsibilityName) is { IsExact: true } responsibility)
        {
            dataRequest.PartitionKey = PartitionKeys.GetResponsibility(project, responsibility.Value);
        }

        AddNameQuery<Execution>(conditions, subjectNameQuery, nameof(subjectNameQuery), e => e.SubjectName);
        AddNameQuery<Execution>(conditions, contextNameQuery, nameof(contextNameQuery), e => e.Name);

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Execution>());
    }

    [Function(nameof(GetUnits))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetUnits, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter("responsibilityNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The responsibility name query to filter the units.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<Unit>), Description = "The list of units.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetUnits(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.Units)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? responsibilityNameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.Unit
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<Unit>(conditions, responsibilityNameQuery, nameof(responsibilityNameQuery), u => u.ResponsibilityName) is { IsExact: true } responsibility)
        {
            dataRequest.PartitionKey = PartitionKeys.GetResponsibility(project, responsibility.Value);
        }

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<Unit>());
    }

    [Function(nameof(GetUnitsOfExecution))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Annotations.GetUnitsOfExecution, Definitions.Tags.Annotations)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter("responsibilityNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The responsibility name query to filter the units of execution.")]
    [OpenApiParameter("unitNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The unit name query to filter the units of execution.")]
    [OpenApiParameter("subjectNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The subject name query to filter the units of execution.")]
    [OpenApiParameter("contextNameQuery", In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = "The context name query to filter the units of execution.")]
    [OpenApiParameter(Definitions.Parameters.ContinuationToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ContinuationToken)]
    [OpenApiParameter(Definitions.Parameters.IncludeInactive, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeInactive)]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeleted)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AnnotationsResponse<UnitOfExecution>), Description = "The list of units of execution.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequest)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAnnotationRead)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetUnitsOfExecution(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Annotations.V1.UnitsOfExecution)]
        HttpRequestData request,
        string organization,
        string project,
        string view,
        [FromQuery] string? responsibilityNameQuery = null,
        [FromQuery] string? unitNameQuery = null,
        [FromQuery] string? subjectNameQuery = null,
        [FromQuery] string? contextNameQuery = null,
        [FromQuery] string? continuationToken = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] bool includeDeleted = false)
    {
        await request.CheckAccessToProjectAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(organization, project, view);

        var conditions = new List<AnnotationsRequest.ICondition>();
        var dataRequest = new AnnotationsRequest
        {
            Types =
            [
                AnnotationType.UnitOfExecution
            ],
            Conditions = conditions,
            ContinuationToken = continuationToken,
            IncludeInactive = includeInactive,
            Deleted = DeletedFilter(includeDeleted),
            Organization = organization,
            Project = project,
            View = view,
        };

        if (AddNameQuery<UnitOfExecution>(conditions, responsibilityNameQuery, nameof(responsibilityNameQuery), u => u.ResponsibilityName) is { IsExact: true } responsibility)
        {
            dataRequest.PartitionKey = PartitionKeys.GetResponsibility(project, responsibility.Value);
        }

        AddNameQuery<UnitOfExecution>(conditions, unitNameQuery, nameof(unitNameQuery), u => u.UnitName);
        AddNameQuery<UnitOfExecution>(conditions, subjectNameQuery, nameof(subjectNameQuery), u => u.SubjectName);
        AddNameQuery<UnitOfExecution>(conditions, contextNameQuery, nameof(contextNameQuery), u => u.ContextName);

        var response = await _annotations.GetAnnotationsAsync(dataRequest);
        return new OkObjectResult(response.AsTyped<UnitOfExecution>());
    }

    // The annotation of a body, read into the given runtime type. A member type the serializer cannot read throws
    // NotSupportedException for every body that has the member, as the relation arrays did before their converter
    // (424-129): a defect of the model, not of the body. The body still cannot be stored, so it fails as an invalid
    // body (400), with a fixed message instead of the serializer's, which names CLR types.
    internal static object? DeserializeBody(JsonElement element, Type runtimeType)
    {
        try
        {
            return element.Deserialize(runtimeType, AnnotationBodyOptions);
        }
        catch (NotSupportedException exception)
        {
            throw new JsonException("A member of the annotation has a type the API cannot read.", exception);
        }
    }

    // The patch format of the body by its media type; application/json, or none, leaves it to the body (null). False
    // for any other media type.
    private static bool TryGetPatchFormat(HttpRequestData request, out AnnotationPatchFormat? format)
    {
        format = null;

        if (!request.Headers.TryGetValues(HeaderNames.ContentType, out var values)
            || string.Join(",", values) is not { Length: > 0 } contentType)
        {
            return true;
        }

        if (!MediaTypeHeaderValue.TryParse(contentType, out var mediaType))
        {
            return false;
        }

        if (mediaType.MediaType.Equals(Definitions.ContentTypes.MergePatch, StringComparison.OrdinalIgnoreCase))
        {
            format = AnnotationPatchFormat.MergePatch;
            return true;
        }

        if (mediaType.MediaType.Equals(Definitions.ContentTypes.JsonPatch, StringComparison.OrdinalIgnoreCase))
        {
            format = AnnotationPatchFormat.JsonPatch;
            return true;
        }

        return mediaType.MediaType.Equals(Definitions.ContentTypes.Json, StringComparison.OrdinalIgnoreCase);
    }

    // A merge patch is an object and a JSON Patch an array; without a format, the body tells it.
    private static AnnotationPatch ReadPatch(JsonNode? body, AnnotationPatchFormat? format)
    {
        return (format, body) switch
        {
            (AnnotationPatchFormat.MergePatch or null, JsonObject document) => AnnotationPatch.Merge(document),
            (AnnotationPatchFormat.JsonPatch or null, JsonArray operations) => AnnotationPatch.Json(operations),
            (AnnotationPatchFormat.MergePatch, _) => throw new InvalidOperationException("A merge patch (RFC 7396) of an annotation is a JSON object."),
            (AnnotationPatchFormat.JsonPatch, _) => throw new InvalidOperationException("A JSON Patch (RFC 6902) is a JSON array of operations."),
            _ => throw new InvalidOperationException("A patch is a JSON object (a merge patch) or a JSON array (a JSON Patch)."),
        };
    }

    // The ETag of the version a body comes from, when the service tells it.
    private static void SetEntityTag(HttpRequestData request, string? marker)
    {
        if (AnnotationEntityTags.ToHeader(marker) is { } entityTag)
        {
            request.SetResponseHeader(HeaderNames.ETag, entityTag);
        }
    }

    private static AnnotationDeletedFilter DeletedFilter(bool includeDeleted)
    {
        return includeDeleted ? AnnotationDeletedFilter.Include : AnnotationDeletedFilter.Exclude;
    }

    // The condition of a name query on one name of the listed type. Answers the query, so that an exact one can narrow
    // the read to its partition, or null without one. An invalid pattern throws InvalidInputException (400) before
    // the read.
    private static NameQuery? AddNameQuery<TAnnotation>(List<AnnotationsRequest.ICondition> conditions, string? text, string parameter, Expression<Func<TAnnotation, string?>> name)
        where TAnnotation : Annotation
    {
        var query = NameQuery.Parse(text, parameter);

        if (query is not null)
        {
            conditions.Add(query.ToCondition(name));
        }

        return query;
    }

    // A unit element that carries a trigger is the concrete Unit, so the values reach normalization.
    // Every other element stays a base Annotation and keeps today's defaults.
    private static Annotation DeserializeAnnotationElement(JsonElement element)
    {
        var runtimeType = IsUnitElement(element) && HasUnitMember(element) ? typeof(Unit) : typeof(Annotation);
        var deserialized = DeserializeBody(element, runtimeType);

        if (deserialized is not Annotation annotation)
        {
            throw new JsonException("No annotation object in body.");
        }

        return annotation;
    }

    private static bool IsUnitElement(JsonElement element)
    {
        if (!TryGetProperty(element, nameof(Annotation.AnnotationType), out var type) || type.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return Enum.TryParse(type.GetString(), ignoreCase: true, out AnnotationType annotationType)
            && annotationType == AnnotationType.Unit;
    }

    private static bool HasUnitMember(JsonElement element)
    {
        return TryGetProperty(element, nameof(Unit.UnitType), out _)
            || TryGetProperty(element, nameof(Unit.UnitDefinition), out _);
    }

    private static string? AnnotationKeyOf(JsonElement element)
    {
        return TryGetProperty(element, nameof(Annotation.AnnotationKey), out var key) && key.ValueKind == JsonValueKind.String
            ? key.GetString()
            : null;
    }

    // The last case-insensitive match wins, as deserialization does. The value stays valid for the document.
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        var found = false;
        value = default;

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    found = true;
                }
            }
        }

        return found;
    }

    // Only a defect of a model fails a body with a NotSupportedException inside (DeserializeBody), so that one is
    // logged; a body that is just invalid is not.
    private void LogUnreadableMember(JsonException exception)
    {
        if (exception.InnerException is NotSupportedException unreadable)
        {
            _logger.LogError(unreadable, "An annotation body has a member of a type the serializer cannot read.");
        }
    }
}
