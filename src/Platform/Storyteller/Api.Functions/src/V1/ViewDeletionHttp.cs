using System.Net;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Deleting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

// Deleting a view of a project, with a restore window and a purge in the background
// (docs/Platform/Storyteller/access.md#deletion). A view is managed by the Administrators of its project; the view default
// is never deleted. The changes are for the person alone, in this order: a user (machines 403), no actor (403
// ActorRestricted), the Administrator role (403), default (409), the typed name (400 ConfirmationRequired) and a recent
// sign-in (401 StepUpRequired); the service decides the role again on the project's point it writes. The reads are for
// Administrators, through an actor too, without a confirmation or a step-up. The project's check answers for a deleted
// organization or project; a deleted view is what these routes are about, so none of them refuses it.
public class ViewDeletionHttp
{
    // Machines have no role, so the lifecycle of a view is for users only.
    private const string ManagingViewsNeedsUser = "Managing views needs a user with the Administrator role.";

    private readonly IDeletionService _deletions;
    private readonly IAccessService _access;

    public ViewDeletionHttp(IDeletionService deletions, IAccessService access)
    {
        _deletions = deletions;
        _access = access;
    }

    [Function(nameof(GetViewDeletionPreview))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.GetViewDeletionPreview, Definitions.Tags.Annotations, Description = "What deleting the view would remove: the counts of its annotations, configurations, public pairs and secrets. The counts are kept for up to 3 minutes (CountedAt). Needs the Administrator role of the project.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(DeletionPreview), Description = "What the delete would remove.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The project or the view doesn't exist (NotFound), or the view, its project or its organization is deleted already (ErrorCode ViewDeleted, ProjectDeleted or OrganizationDeleted; Details hold the deletion).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is default, which is never deleted (ErrorCode DefaultViewProtected).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetViewDeletionPreview(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Views.V1.ViewDeletionPreview)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        request.EnsureUser(ManagingViewsNeedsUser);
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);
        DeletionRequests.EnsureNotDefaultView(view);

        var preview = await _deletions.PreviewViewAsync(organization, project, view, request.FunctionContext.CancellationToken);
        return new OkObjectResult(preview);
    }

    [Function(nameof(DeleteView))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.DeleteView, Definitions.Tags.Annotations, Description = "Deletes the view. It is gone from the lists of views and refused at once, and restorable until PurgeAfter (Deletion:RetentionDays after the delete); then the purge removes its annotations, configurations, schemas, templates, pairs, key/value audit, transfers and archives in the background. The view default is never deleted. Needs the Administrator role of the project, a recent sign-in, the view's name typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmView)]
    [OpenApiResponseWithBody(HttpStatusCode.Accepted, Definitions.ContentTypes.Json, typeof(ViewDeletion), Description = "The deletion: the view is left out of the lists and refused at once, and stays restorable until PurgeAfter; then the purge removes it in the background. A repeated delete answers the same deletion. Location points to the deletion.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is default, which is never deleted (ErrorCode DefaultViewProtected), or the project was changed concurrently (ErrorCode Conflict); try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> DeleteView(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Views.V1.View)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        await CheckChangeAsync(request, organization, project, view, "delete");

        var deletion = await _deletions.DeleteViewAsync(organization, project, view, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new AcceptedResult(DeletionRequests.DeletionLocation(request, deletion.DeletionId, isPurge: false), deletion);
    }

    [Function(nameof(GetViewDeletion))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.GetViewDeletion, Definitions.Tags.Annotations, Description = "The latest deletion of the view, or the one with id, while the project is the one whose view was deleted (a later project of the same name never shows it). Needs the Administrator role of the project; CanRestore says whether the view can be restored now.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.DeletionIdQuery)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(ViewDeletion), Description = "The deletion; a terminal one (Purged, Restored) stays for 14 days.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view has no deletion (NotFound), or its project or organization is deleted (ErrorCode ProjectDeleted or OrganizationDeleted; Details hold the deletion).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetViewDeletion(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Views.V1.ViewDeletion)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        request.EnsureUser(ManagingViewsNeedsUser);
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);

        var deletion = await _deletions.GetViewDeletionAsync(
            organization,
            project,
            view,
            DeletionRequests.GetDeletionId(request),
            request.FunctionContext.CancellationToken);

        return deletion is null
            ? throw new NotFoundException($"No deletion of the view '{view}' of the project '{organization}.{project}' was found.")
            : new OkObjectResult(deletion);
    }

    [Function(nameof(RestoreView))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.RestoreView, Definitions.Tags.Annotations, Description = "Restores the deleted view with all its data while its purge has not started (also after PurgeAfter until the purge claims it); a view that had a registration is registered again. A view that is not deleted is answered as it is. Needs the Administrator role of the project, a recent sign-in, the view's name typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmView)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(View), Description = "The restored view.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is default (ErrorCode DefaultViewProtected), the purge has started, so the view can no longer be restored (ErrorCode DeletionInProgress), or the project was changed concurrently (ErrorCode Conflict).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> RestoreView(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Views.V1.ViewRestore)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        await CheckChangeAsync(request, organization, project, view, "restore");

        var restored = await _deletions.RestoreViewAsync(organization, project, view, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new OkObjectResult(restored);
    }

    [Function(nameof(PurgeView))]
    [UserOnly(ManagingViewsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Views.PurgeView, Definitions.Tags.Annotations, Description = "Delete now: the purge of the deleted view starts at once, without waiting for PurgeAfter; it can no longer be restored once the purge starts. Needs the Administrator role of the project, a recent sign-in, the view's name typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmView)]
    [OpenApiResponseWithBody(HttpStatusCode.Accepted, Definitions.ContentTypes.Json, typeof(ViewDeletion), Description = Definitions.Descriptions.ResponseAccessPointPurgeRequested + " Location points to the deletion.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The view is default (ErrorCode DefaultViewProtected), the view is not deleted (ErrorCode TargetNotDeleted), or the project was changed concurrently (ErrorCode Conflict).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenViewDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PurgeView(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Views.V1.ViewPurge)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        await CheckChangeAsync(request, organization, project, view, "purge");

        var deletion = await _deletions.RequestViewPurgeAsync(organization, project, view, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new AcceptedResult(DeletionRequests.DeletionLocation(request, deletion.DeletionId, isPurge: true), deletion);
    }

    // The checks of a delete, a restore and a purge request, in the order of spec 424-390, 13: what a new sign-in cannot
    // fix first, the step-up last and outside any try, so its challenge header is kept. The project's check answers for a
    // deleted organization or project (ancestor first); the view itself is never checked for a deletion here.
    private async Task CheckChangeAsync(HttpRequestData request, string organization, string project, string view, string action)
    {
        request.EnsureUser(ManagingViewsNeedsUser);
        request.EnsureNoActor();
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Administrator);
        DeletionRequests.EnsureNotDefaultView(view);
        DeletionRequests.EnsureConfirmed(request, view, action);
        request.EnsureRecentSignIn();
    }
}
