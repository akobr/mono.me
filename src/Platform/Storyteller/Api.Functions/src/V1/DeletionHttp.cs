using System.Net;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Deleting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

// Deleting an organization (with all its projects) or a project, with a restore window and a purge in the background
// (docs/Platform/Storyteller/access.md#deletion). An organization is managed by its Owners, a project by its Owners and
// the Owners of its organization. The changes are for the person alone, in this order: a user (machines 403), no actor
// (403 ActorRestricted), the role (403), the exhibition (409), the typed key (400 ConfirmationRequired) and a recent
// sign-in (401 StepUpRequired); the service decides the role again on the points it writes. The reads are for users,
// through an actor too, without a confirmation or a step-up. None of these routes asks whether the target is deleted:
// they are how a deleted target is seen, restored and purged.
public class DeletionHttp
{
    private readonly IDeletionService _deletions;
    private readonly IAccessService _access;
    private readonly ExhibitionDeletionProtection _protection;

    public DeletionHttp(IDeletionService deletions, IAccessService access, IOptions<ExhibitionOptions>? exhibitionOptions = null)
    {
        _deletions = deletions;
        _access = access;
        _protection = new ExhibitionDeletionProtection(exhibitionOptions ?? Options.Create(new ExhibitionOptions()));
    }

    [Function(nameof(GetAccessPointDeletionPreview))]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAccessPointDeletionPreview, Definitions.Tags.Access, Description = "What deleting the organization or the project would remove: for an organization every project in it (members or not), and the counts of views, annotations, configurations, public pairs, secrets, machines, members and pending invitations. The counts are kept for up to 3 minutes (CountedAt). Needs the Owner role of the organization, or for a project of the project or of its organization.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.AccessPointKey)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(DeletionPreview), Description = "What the delete would remove.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The access point doesn't exist (NotFound), or it or its organization is deleted already (ErrorCode OrganizationDeleted or ProjectDeleted; Details hold the deletion).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAccessPointDeletionPreview(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.AccessPointDeletionPreview)]
        HttpRequestData request,
        string key)
    {
        var pointKey = DeletionRequests.NormalizeKey(key);
        await request.CheckUserMayManageDeletionAsync(_access, pointKey);

        var preview = await _deletions.PreviewAccessPointAsync(pointKey, request.FunctionContext.CancellationToken);
        return new OkObjectResult(preview);
    }

    [Function(nameof(DeleteAccessPoint))]
    [OpenApiOperation(Definitions.RouteIds.Access.DeleteAccessPoint, Definitions.Tags.Access, Description = "Deletes the organization (with every project in it) or the project. It is gone from every list and refused at once, and restorable until PurgeAfter (Deletion:RetentionDays after the delete); then the purge removes its data, machines, keys, archives, invitations and memberships in the background. The access audit stays. Needs the Owner role of the organization, or for a project of the project or of its organization, a recent sign-in, the key typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.AccessPointKey)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmAccessPoint)]
    [OpenApiResponseWithBody(HttpStatusCode.Accepted, Definitions.ContentTypes.Json, typeof(AccessPointDeletion), Description = Definitions.Descriptions.ResponseAccessPointDeleted + " Location points to the deletion.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The deployment's exhibition uses the organization or the project (ErrorCode ExhibitionInUse), or it was changed concurrently (ErrorCode Conflict); try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> DeleteAccessPoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Access.V1.AccessPoint)]
        HttpRequestData request,
        string key)
    {
        var pointKey = await CheckChangeAsync(request, key, "delete", isProtected: true);

        var deletion = await _deletions.DeleteAccessPointAsync(pointKey, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new AcceptedResult(DeletionRequests.DeletionLocation(request, deletion.DeletionId, isPurge: false), deletion);
    }

    [Function(nameof(GetAccessPointDeletion))]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAccessPointDeletion, Definitions.Tags.Access, Description = "The latest deletion of the organization or the project, or the one with id; for a project of a deleted organization, the organization's. For its members and the Owners of its organization while the target is the one deleted (a later target of the same name never shows it), and for the person who deleted it or asked for its purge. Only those who may restore or purge it get Projects, Progress and Report; CanRestore says whether the caller may restore it now.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.AccessPointKey)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.DeletionIdQuery)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPointDeletion), Description = "The deletion; a terminal one (Purged, Restored) stays for 14 days.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "There is no deletion of the target that the caller may read (NotFound).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAccessPointDeletion(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.AccessPointDeletion)]
        HttpRequestData request,
        string key)
    {
        request.EnsureUser();
        var pointKey = DeletionRequests.NormalizeKey(key);

        // The service decides who may read it (TenantGate.Service), by the caller's account and the identity of the point.
        var deletion = await _deletions.GetAccessPointDeletionAsync(
            pointKey,
            DeletionRequests.GetDeletionId(request),
            request.GetIdentityUniqueId(),
            request.FunctionContext.CancellationToken);

        return deletion is null
            ? throw new NotFoundException($"No deletion of '{pointKey}' was found.")
            : new OkObjectResult(deletion);
    }

    [Function(nameof(GetDeletions))]
    [OpenApiOperation(Definitions.RouteIds.Access.GetDeletions, Definitions.Tags.Access, Description = "The open deletions (Pending, Purging, Failed) of the organizations the caller owns and of the projects the caller owns or whose organization the caller owns, newest first, with CanRestore.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(DeletionList), Description = "The open deletions, newest first.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The account doesn't exist.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetDeletions(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Deletions)]
        HttpRequestData request)
    {
        request.EnsureUser();

        var deletions = await _deletions.GetDeletionsAsync(request.GetIdentityUniqueId(), request.FunctionContext.CancellationToken);
        return new OkObjectResult(new DeletionList { Items = deletions });
    }

    [Function(nameof(RestoreAccessPoint))]
    [OpenApiOperation(Definitions.RouteIds.Access.RestoreAccessPoint, Definitions.Tags.Access, Description = "Restores the deleted organization or project with everything in it, while its purge has not started (also after PurgeAfter until the purge claims it). The projects of an organization that were deleted on their own before stay deleted. A target that is not deleted is answered as it is. An Owner of the organization without the Administrator role of the project gets only its Key and Deletion (an empty AccessMap). Needs the Owner role of the organization, or for a project of the project or of its organization, a recent sign-in, the key typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.AccessPointKey)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmAccessPoint)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The restored access point.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The purge has started, so the target can no longer be restored (ErrorCode DeletionInProgress), or it was changed concurrently (ErrorCode Conflict); try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> RestoreAccessPoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.AccessPointRestore)]
        HttpRequestData request,
        string key)
    {
        var pointKey = await CheckChangeAsync(request, key, "restore", isProtected: false);

        var point = await _deletions.RestoreAccessPointAsync(pointKey, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new OkObjectResult(point);
    }

    [Function(nameof(PurgeAccessPoint))]
    [OpenApiOperation(Definitions.RouteIds.Access.PurgeAccessPoint, Definitions.Tags.Access, Description = "Delete now: the purge of the deleted organization or project starts at once, without waiting for PurgeAfter; it can no longer be restored once the purge starts. Needs the Owner role of the organization, or for a project of the project or of its organization, a recent sign-in, the key typed again in confirm, and no actor.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.AccessPointKey)]
    [OpenApiParameter(Definitions.Parameters.Confirm, In = ParameterLocation.Query, Required = true, Type = typeof(string), Description = Definitions.Descriptions.ConfirmAccessPoint)]
    [OpenApiResponseWithBody(HttpStatusCode.Accepted, Definitions.ContentTypes.Json, typeof(AccessPointDeletion), Description = Definitions.Descriptions.ResponseAccessPointPurgeRequested + " Location points to the deletion.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConfirmationRequired)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The organization or the project is not deleted (ErrorCode TargetNotDeleted), the deployment's exhibition uses it (ErrorCode ExhibitionInUse), or it was changed concurrently (ErrorCode Conflict).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenAccessPointDeletion)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PurgeAccessPoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.AccessPointPurge)]
        HttpRequestData request,
        string key)
    {
        var pointKey = await CheckChangeAsync(request, key, "purge", isProtected: true);

        var deletion = await _deletions.RequestAccessPointPurgeAsync(pointKey, request.GetAccessCaller(), request.FunctionContext.CancellationToken);
        return new AcceptedResult(DeletionRequests.DeletionLocation(request, deletion.DeletionId, isPurge: true), deletion);
    }

    // The checks of a delete, a restore and a purge request, in the order of spec 424-390, 13: what a new sign-in cannot
    // fix first, the step-up last and outside any try, so its challenge header is kept. The exhibition is protected from
    // a delete and a purge, not from a restore.
    private async Task<string> CheckChangeAsync(HttpRequestData request, string key, string action, bool isProtected)
    {
        request.EnsureUser();
        request.EnsureNoActor();

        var pointKey = DeletionRequests.NormalizeKey(key);
        await request.CheckUserMayManageDeletionAsync(_access, pointKey);

        if (isProtected)
        {
            DeletionRequests.EnsureNotProtected(_protection, pointKey);
        }

        DeletionRequests.EnsureConfirmed(request, pointKey, action);
        request.EnsureRecentSignIn();
        return pointKey;
    }
}
