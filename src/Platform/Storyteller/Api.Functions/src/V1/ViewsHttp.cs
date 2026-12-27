using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

// The views of a project. Views stay implicit for writes; the registry adds descriptions and a cheap list.
public class ViewsHttp
{
    // Machines have no role, so the Administrator operations on views are for users only.
    private const string ManagingViewsNeedsUser = "Managing views needs a user with the Administrator role.";

    private readonly IViewService _views;
    private readonly IAccessService _access;
    private readonly JsonSerializerOptions _bodyJsonOptions;

    public ViewsHttp(IViewService views, IAccessService access, IOptions<JsonOptions> jsonOptions)
    {
        _views = views;
        _access = access;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
    }

    [Function(nameof(GetViews))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Views.GetViews, Definitions.Tags.Annotations, Description = "Registered views of the project and \"default\". With discover=true (Administrator), also views found in the project's data; with includeDeleted=true (Administrator), also the deleted views with their Deletion.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Discover, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = "Also scan the project's data for views that are not registered (IsRegistered = false). Needs Administrator.")]
    [OpenApiParameter(Definitions.Parameters.IncludeDeleted, In = ParameterLocation.Query, Required = false, Type = typeof(bool), Description = Definitions.Descriptions.IncludeDeletedViews)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<View>), Description = "The views, \"default\" first.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViews)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetViews(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Views.V1.Views)]
        HttpRequestData request,
        string organization,
        string project,
        [FromQuery] bool discover = false,
        [FromQuery] bool includeDeleted = false)
    {
        if (discover || includeDeleted)
        {
            // Discovery scans the project's data for views, and the deleted views are for those who may restore them:
            // Administrator operations.
            request.EnsureUser(ManagingViewsNeedsUser);
            await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);
        }
        else
        {
            // The views hold no annotation data, so a machine restricted to an annotation lists them too, and either
            // read scope is enough: a machine for configurations only lists them as well.
            await request.CheckAccessToProjectMetadataAsync(_access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead, MachineScope.ConfigurationRead);
        }

        var views = await _views.GetViewsAsync(organization, project, discover, includeDeleted);
        return new OkObjectResult(views);
    }

    [Function(nameof(CreateView))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.CreateView, Definitions.Tags.Annotations, Description = "Registers a view with an optional description. Needs Administrator.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(ViewCreate), Description = "The view name (2 to 63 lower-case letters, digits or hyphens) and an optional description.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(View), Description = "The registered view.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The name is not valid or reserved (InvalidName).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is already registered, or is \"default\" (ViewExists), or it is deleted (ViewDeleted; Details hold the deletion): restore it, or wait until it is purged.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> CreateView(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Views.V1.Views)]
        HttpRequestData request,
        string organization,
        string project)
    {
        request.EnsureUser(ManagingViewsNeedsUser);
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);
        var (model, invalidBody) = await request.ReadJsonBodyAsync<ViewCreate>(_bodyJsonOptions, "a view", RequestBodyLimits.View);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (model is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The view is missing."));
        }

        var view = await _views.CreateViewAsync(organization, project, model, request.GetAuditActor());
        return new OkObjectResult(view);
    }

    [Function(nameof(UpdateView))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.UpdateView, Definitions.Tags.Annotations, Description = "Sets the description of a view and registers it when needed. Needs Administrator.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(ViewUpdate), Description = "The new description; empty clears it.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(View), Description = "The registered view.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The name is not valid or reserved (InvalidName).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is deleted (ViewDeleted; Details hold the deletion): restore it, or wait until it is purged.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> UpdateView(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Views.V1.View)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        request.EnsureUser(ManagingViewsNeedsUser);
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);
        var (model, invalidBody) = await request.ReadJsonBodyAsync<ViewUpdate>(_bodyJsonOptions, "a view update", RequestBodyLimits.View);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        // Without a body, the description is cleared.
        var updated = await _views.UpdateViewAsync(organization, project, view, model ?? new ViewUpdate(), request.GetAuditActor());
        return new OkObjectResult(updated);
    }
}
