using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

// The webhooks of a project's change events (spec 424-49, section 8.3). A webhook sends the project's activity to another
// system, so only users with the Administrator role manage them, never machines, and every change needs a recent sign-in
// (Auth:StepUp). The URL is write-only, as it is often a credential itself, and the signing secret is answered once, to
// the create and to a rotation, which an actor under NoSecretReveal may not ask for. The checks come in a fixed order:
// the access first, before any service is touched, then whether the deployment has change events (501), then the body
// (400), the refusals a new sign-in cannot lift (403, 404), and the step-up (401) last.
public class WebhooksHttp
{
    private readonly IAccessService _access;
    private readonly WebhookService _webhooks;
    private readonly ChangeEventsOptions _options;
    private readonly JsonSerializerOptions _bodyJsonOptions;

    public WebhooksHttp(IAccessService access, WebhookService webhooks, IOptions<ChangeEventsOptions> options, IOptions<JsonOptions> jsonOptions)
    {
        _access = access;
        _webhooks = webhooks;
        _options = options.Value;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
    }

    private bool AllowPrivateNetworks => _options.Webhooks?.AllowPrivateNetworks ?? false;

    [Function(nameof(ListWebhooks))]
    [OpenApiOperation(Definitions.RouteIds.Events.ListWebhooks, Definitions.Tags.Events, Description = "The webhooks of the project's change events. Administrator only.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<Webhook>), Description = Definitions.Descriptions.ResponseWebhooks)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhooks)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedChangeEvents)]
    public async Task<IActionResult> ListWebhooks(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Events.V1.Webhooks)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await CheckAsync(request, organization, project);
        return new OkObjectResult(await _webhooks.ListAsync(organization, project, request.FunctionContext.CancellationToken));
    }

    [Function(nameof(CreateWebhook))]
    [OpenApiOperation(Definitions.RouteIds.Events.CreateWebhook, Definitions.Tags.Events, Description = "Creates a webhook: the events of the project's views (all by default) and types (all by default) are posted to its URL as CloudEvents batches, signed as Standard Webhooks with the secret of the answer, which no other answer shows again. The URL and the secret are stored protected at the project's default secret level (Standard, Hsm or Byok). At most 10 webhooks per project by default. Administrator only, after a recent sign-in.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(WebhookCreate), Required = true, Description = "The URL, an optional description, the views and types, whether the events name who made the change, and whether it is enabled.")]
    [OpenApiResponseWithBody(HttpStatusCode.Created, Definitions.ContentTypes.Json, typeof(WebhookWithSecret), Description = Definitions.Descriptions.ResponseWebhookWithSecret)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequestWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhookSecret)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictWebhookCreate)]
    [OpenApiResponseWithBody(HttpStatusCode.RequestEntityTooLarge, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBodyTooLargeWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.FailedDependency, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseFailedDependency)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedWebhookWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.ServiceUnavailable, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseServiceUnavailable)]
    public async Task<IActionResult> CreateWebhook(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Events.V1.Webhooks)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await CheckAsync(request, organization, project);
        var (create, invalidBody) = await request.ReadJsonBodyAsync<WebhookCreate>(_bodyJsonOptions, "a webhook", RequestBodyLimits.Webhook, ErrorCodes.InvalidWebhook);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (create is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("A body with the Url of the webhook is required.") { ErrorCode = ErrorCodes.InvalidWebhook });
        }

        // The rules of the settings, the actor and the step-up before anything is protected or stored; outside any try
        // that maps exceptions to results, so the challenge header of the step-up is kept.
        WebhookRules.Validate(create, AllowPrivateNetworks);
        EnsureActorMayRevealSecrets(request);
        request.EnsureRecentSignIn();

        var created = await _webhooks.CreateAsync(organization, project, create, request.GetAuditActor(), request.FunctionContext.CancellationToken);
        request.MarkNoStore();
        return new ObjectResult(created) { StatusCode = StatusCodes.Status201Created };
    }

    [Function(nameof(GetWebhook))]
    [OpenApiOperation(Definitions.RouteIds.Events.GetWebhook, Definitions.Tags.Events, Description = "A webhook of the project's change events, with the state of its deliveries. Administrator only.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.WebhookId)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Webhook), Description = Definitions.Descriptions.ResponseWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundWebhook)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhooks)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedChangeEvents)]
    public async Task<IActionResult> GetWebhook(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Events.V1.Webhook)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await CheckAsync(request, organization, project);
        return new OkObjectResult(await _webhooks.GetAsync(organization, project, id, request.FunctionContext.CancellationToken));
    }

    [Function(nameof(UpdateWebhook))]
    [OpenApiOperation(Definitions.RouteIds.Events.UpdateWebhook, Definitions.Tags.Events, Description = "Replaces the settings of a webhook; a member left out takes its default, except Url, which stays when it is left out. Enabling a disabled webhook clears its failed deliveries, a new Url clears them too, and either tries the pages that failed again at once; the deliveries of a view resume where they stopped with its next change, as long as the view's log keeps the events. A view the webhook no longer takes loses its place: taken again, it starts with its next change. Administrator only, after a recent sign-in.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.WebhookId)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(WebhookUpdate), Required = true, Description = "The settings of the webhook, and a new Url or none to keep it.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Webhook), Description = Definitions.Descriptions.ResponseWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequestWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhooks)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictWebhookWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.RequestEntityTooLarge, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBodyTooLargeWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.FailedDependency, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseFailedDependency)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedWebhookWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.ServiceUnavailable, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseServiceUnavailable)]
    public async Task<IActionResult> UpdateWebhook(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Events.V1.Webhook)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await CheckAsync(request, organization, project);
        var (update, invalidBody) = await request.ReadJsonBodyAsync<WebhookUpdate>(_bodyJsonOptions, "a webhook update", RequestBodyLimits.Webhook, ErrorCodes.InvalidWebhook);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (update is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("A body with the settings of the webhook is required.") { ErrorCode = ErrorCodes.InvalidWebhook });
        }

        WebhookRules.Validate(update, AllowPrivateNetworks);
        await EnsureExistsAsync(request, organization, project, id);
        request.EnsureRecentSignIn();

        return new OkObjectResult(await _webhooks.UpdateAsync(organization, project, id, update, request.GetAuditActor(), request.FunctionContext.CancellationToken));
    }

    [Function(nameof(RotateWebhookSecret))]
    [OpenApiOperation(Definitions.RouteIds.Events.RotateWebhookSecret, Definitions.Tags.Events, Description = "Gives the webhook a new signing secret, answered only now. The previous secret keeps signing the deliveries beside the new one (a second v1 signature) for 24 hours by default, so the receiver can switch without losing one. Administrator only, after a recent sign-in.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.WebhookId)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(WebhookWithSecret), Description = Definitions.Descriptions.ResponseWebhookWithSecret)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhookSecret)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictWebhookWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.FailedDependency, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseFailedDependency)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedWebhookWrite)]
    [OpenApiResponseWithBody(HttpStatusCode.ServiceUnavailable, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseServiceUnavailable)]
    public async Task<IActionResult> RotateWebhookSecret(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Events.V1.WebhookSecret)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await CheckAsync(request, organization, project);
        EnsureActorMayRevealSecrets(request);
        await EnsureExistsAsync(request, organization, project, id);
        request.EnsureRecentSignIn();

        var rotated = await _webhooks.RotateSecretAsync(organization, project, id, request.GetAuditActor(), request.FunctionContext.CancellationToken);
        request.MarkNoStore();
        return new OkObjectResult(rotated);
    }

    [Function(nameof(DeleteWebhook))]
    [OpenApiOperation(Definitions.RouteIds.Events.DeleteWebhook, Definitions.Tags.Events, Description = "Deletes a webhook and the cursors of its deliveries; nothing more is posted to its URL. Administrator only, after a recent sign-in.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.WebhookId)]
    [OpenApiResponseWithoutBody(HttpStatusCode.NoContent, Description = "Deleted.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotFoundWebhook)]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenWebhooks)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedChangeEvents)]
    public async Task<IActionResult> DeleteWebhook(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Events.V1.Webhook)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await CheckAsync(request, organization, project);
        await EnsureExistsAsync(request, organization, project, id);
        request.EnsureRecentSignIn();

        await _webhooks.DeleteAsync(organization, project, id, request.FunctionContext.CancellationToken);
        return new NoContentResult();
    }

    // An actor under NoSecretReveal may not receive a signing secret, which lets its holder forge the project's events. Not
    // a role check, so it runs in every build, DEV_AUTH included.
    private static void EnsureActorMayRevealSecrets(HttpRequestData request)
    {
        if (request.HasActorRestriction(ActorRestrictions.NoSecretReveal))
        {
            throw KeyValueErrors.ActorRestricted();
        }
    }

    // Users with the Administrator role only, never a machine; then 501 while the deployment has no change events.
    private async Task CheckAsync(HttpRequestData request, string organization, string project)
    {
        await KeyValueAuthorization.CheckAdministratorAsync(request, _access, organization, project);

        if (!_options.Enabled)
        {
            throw new FeatureNotConfiguredException("Change events are not turned on in this deployment.", ErrorCodes.ChangeEventsNotConfigured);
        }
    }

    // A webhook that does not exist is refused before the step-up, which a new sign-in cannot fix; the service answers the
    // same for one deleted after this read.
    private async Task EnsureExistsAsync(HttpRequestData request, string organization, string project, string id)
    {
        if (await _webhooks.FindAsync(organization, project, id, request.FunctionContext.CancellationToken) is null)
        {
            throw new NotFoundException($"The webhook '{id}' does not exist.", ErrorCodes.WebhookNotFound);
        }
    }
}
