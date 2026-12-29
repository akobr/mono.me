using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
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

// The write consents of a person (424-335): a client app that may only read asks to write in one project and gets a code,
// and the person approves the code, sees and revokes the consent in direct calls. What a consent allows is
// WriteConsentOperations; ActorRestrictionMiddleware checks it for each write. Only the ask comes through an actor.
public class WriteConsentsHttp
{
    private const string ForbiddenRole = Definitions.Descriptions.ResponseForbiddenUserOnly + " The person needs the Contributor role in the project.";
    private const string RequestNotFound = "No request of the signed-in person waits with this code: it is wrong, used, or older than 15 minutes, or somebody else's client app got it (WriteConsentRequestNotFound).";

    private readonly IAccessService _access;
    private readonly IWriteConsentService _consents;
    private readonly JsonSerializerOptions _bodyJsonOptions;

    public WriteConsentsHttp(IAccessService access, IWriteConsentService consents, IOptions<JsonOptions> jsonOptions)
    {
        _access = access;
        _consents = consents;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
    }

    [Function(nameof(RequestWriteConsent))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.RequestWriteConsent, Definitions.Tags.Access, Description = "A client app that acts for the person through an actor, and may only read until the person allows more (the restriction ReadOnlyWithoutConsent), asks to write in a project. The answer is a code the app shows the person, who approves it in the admin UI within 15 minutes; only the person may approve it. Asking again while the request waits answers the same code and starts the 15 minutes again. The app sees whether the person allowed it by repeating its write. While a consent holds, the answer is that consent and no code.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.WriteConsentTarget), Required = true, Description = "The project the client app asks to write in.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Models.WriteConsentStatus), Description = "The request that waits for the person, with its code; or the consent the person gave already.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is missing or names no project (InvalidName).")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The organization or the project is deleted (OrganizationDeleted, ProjectDeleted).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "There is nothing to ask for: a direct call, or a client app that needs no consent to write (Conflict).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = ForbiddenRole + " A token that names no client app can't ask: a consent is for one app.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> RequestWriteConsent(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.AccountWriteConsents)]
        HttpRequestData request)
    {
        request.EnsureUser();

        // ReadOnly next to it never gets here (ActorRestrictionMiddleware): no consent has an effect then.
        if (!request.TryGetDelegatedActor(out var actorId) || !request.HasActorRestriction(ActorRestrictions.ReadOnlyWithoutConsent))
        {
            throw new ConflictException("There is nothing to ask for: the token needs no write consent, the role of the person alone decides what it may write.");
        }

        // The middleware refuses it before; a consent is for one client app.
        if (!request.TryGetDelegatedClient(out var clientId))
        {
            throw ActorRestrictionMiddleware.ReadOnlyRefused();
        }

        var (body, invalidBody) = await request.ReadJsonBodyAsync<Models.WriteConsentTarget>(_bodyJsonOptions, "a project to write in", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        // The names first (400), then what no consent would change: the role and a deleted project.
        RouteNames.EnsureOrganizationAndProject(body?.Organization, body?.Project, "body");
        var organization = body!.Organization!;
        var project = body.Project!;
        await request.CheckUserAccessToProjectAsync(_access, organization, project, AccountRole.Contributor);

        var party = new WriteConsentParty(request.GetIdentityUniqueId(), actorId, clientId, organization, project);
        var cancellationToken = request.FunctionContext.CancellationToken;
        request.MarkNoStore();

        // To extend a consent, the person revokes it first: a code nobody needs would only invite a careless approval.
        return new OkObjectResult(await _consents.FindConsentAsync(party, cancellationToken) is { } consent
            ? new Models.WriteConsentStatus { Consent = ToModel(consent) }
            : new Models.WriteConsentStatus { Request = ToModel(await _consents.RequestAsync(party, cancellationToken)) });
    }

    [Function(nameof(GetWriteConsents))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetWriteConsents, Definitions.Tags.Access, Description = "The client apps the signed-in person lets write, one entry per app and project, the newest first. Ended and revoked consents are not in it. It lists the consents of projects where the person lost the role too, although no write passes there.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IReadOnlyList<Models.WriteConsent>), Description = "The write consents of the person.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly + " Nor through any actor (ErrorCode ActorRestricted): the list is the person's alone.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetWriteConsents(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.AccountWriteConsents)]
        HttpRequestData request)
    {
        request.EnsureUser();

        // The middleware lets every GET of an actor pass; this one is the person's alone.
        request.EnsureNoActor(ActorRefusedOperations.WriteConsentMessage);

        var consents = await _consents.GetConsentsAsync(request.GetIdentityUniqueId(), request.FunctionContext.CancellationToken);
        return new OkObjectResult(consents.Select(ToModel).ToList());
    }

    [Function(nameof(RevokeWriteConsent))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.RevokeWriteConsent, Definitions.Tags.Access, Description = "Takes a write consent back. The next write of the client app is refused (WriteConsentRequired); it keeps reading. It needs no recent sign-in, because it only takes access away.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The id of the write consent.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NoContent, Description = "The client app may no longer write in the project.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The person has no such write consent; it may have ended (NotFound).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> RevokeWriteConsent(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Access.V1.AccountWriteConsent)]
        HttpRequestData request,
        string id)
    {
        request.EnsureUser();
        request.EnsureNoActor(ActorRefusedOperations.WriteConsentMessage);

        return await _consents.RevokeAsync(request.GetIdentityUniqueId(), id, request.GetAccessCaller(), request.FunctionContext.CancellationToken)
            ? new NoContentResult()
            : throw new NotFoundException("There is no such write consent; it may have ended.");
    }

    [Function(nameof(FindWriteConsentRequest))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.FindWriteConsentRequest, Definitions.Tags.Access, Description = "The request behind a code a client app of the signed-in person showed: which app asks to write in which project. It changes nothing. A POST, so the code stays out of the URL.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.WriteConsentLookup), Required = true, Description = "The code the client app showed.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Models.WriteConsentRequest), Description = "The request that waits for the person.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is missing or is not a code.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = RequestNotFound)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> FindWriteConsentRequest(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.WriteConsentLookup)]
        HttpRequestData request)
    {
        request.EnsureUser();
        request.EnsureNoActor(ActorRefusedOperations.WriteConsentMessage);

        var (body, invalidBody) = await request.ReadJsonBodyAsync<Models.WriteConsentLookup>(_bodyJsonOptions, "a code", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (body is null)
        {
            return MissingCode();
        }

        var waiting = await FindAsync(request, body.Code);
        request.MarkNoStore();
        return new OkObjectResult(ToModel(waiting));
    }

    [Function(nameof(ApproveWriteConsent))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.ApproveWriteConsent, Definitions.Tags.Access, Description = "The signed-in person lets the client app behind the code write in the project it asked for, until the consent ends or is revoked. It takes the place of an earlier consent for the same app and project. The app may change annotations, configurations, schemas, templates and public key/values, as far as the person's role allows it; never a secret, a new binding other than @public(key), a permanent delete, access, machines or settings. The code works once.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.WriteConsentApproval), Required = true, Description = "The code the client app showed, and for how many hours it may write: 1 to 168 (7 days), 24 when it is left out.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Models.WriteConsent), Description = "The write consent.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is missing or is not an approval, or ExpiresInHours is not 1 to 168.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = RequestNotFound + " Or the organization or the project was deleted (OrganizationDeleted, ProjectDeleted).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = ForbiddenRole)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> ApproveWriteConsent(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.WriteConsentApprove)]
        HttpRequestData request)
    {
        request.EnsureUser();
        request.EnsureNoActor(ActorRefusedOperations.WriteConsentMessage);

        var (body, invalidBody) = await request.ReadJsonBodyAsync<Models.WriteConsentApproval>(_bodyJsonOptions, "an approval of a write consent", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (body is null)
        {
            return MissingCode();
        }

        var hours = body.ExpiresInHours ?? WriteConsentRules.DefaultExpiresInHours;

        if (hours is < 1 or > WriteConsentRules.MaxExpiresInHours)
        {
            return new BadRequestObjectResult(new ErrorResponse($"ExpiresInHours must be 1 to {WriteConsentRules.MaxExpiresInHours}."));
        }

        // What a new sign-in can't fix comes first, and the sign-in last.
        var waiting = await FindAsync(request, body.Code);
        await request.CheckUserAccessToProjectAsync(_access, waiting.Party.Organization, waiting.Party.Project, AccountRole.Contributor);
        request.EnsureRecentSignIn();

        var consent = await _consents.ApproveAsync(
            request.GetIdentityUniqueId(),
            waiting.Code,
            TimeSpan.FromHours(hours),
            request.GetAccessCaller(),
            request.FunctionContext.CancellationToken) ?? throw NoRequest();
        return new OkObjectResult(ToModel(consent));
    }

    private static BadRequestObjectResult MissingCode()
    {
        return new BadRequestObjectResult(new ErrorResponse("The code is missing."));
    }

    private static NotFoundException NoRequest()
    {
        return new NotFoundException(
            "No request waits with this code: it is wrong, used, older than 15 minutes, or the client app is signed in as somebody else. Ask the app for a new one.",
            ErrorCodes.WriteConsentRequestNotFound);
    }

    private static Models.WriteConsentRequest ToModel(WriteConsentRequest waiting)
    {
        return new Models.WriteConsentRequest
        {
            Code = waiting.Code,
            Organization = waiting.Party.Organization,
            Project = waiting.Party.Project,
            ActorId = waiting.Party.ActorId,
            ClientId = waiting.Party.ClientId,
            ExpiresAt = waiting.ExpiresAt,
        };
    }

    private static Models.WriteConsent ToModel(WriteConsent consent)
    {
        return new Models.WriteConsent
        {
            Id = consent.Id,
            Organization = consent.Party.Organization,
            Project = consent.Party.Project,
            ActorId = consent.Party.ActorId,
            ClientId = consent.Party.ClientId,
            GivenAt = consent.GivenAt,
            ExpiresAt = consent.ExpiresAt,
        };
    }

    private async Task<WriteConsentRequest> FindAsync(HttpRequestData request, string? code)
    {
        return (string.IsNullOrWhiteSpace(code)
            ? null
            : await _consents.FindRequestAsync(request.GetIdentityUniqueId(), code, request.FunctionContext.CancellationToken)) ?? throw NoRequest();
    }
}
