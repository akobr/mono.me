using System.Globalization;
using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Agreements;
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

// The agreements of the deployment (section Legal): the current Customer License Agreement and Data Processing Agreement,
// the privacy policy, and the acceptance of an existing account: the one-time question of the admin UI, and the switch
// of a private person to a business customer. A new account accepts them with its creation (PostAccount,
// JoinExhibition). The settings are read per request.
public class AgreementsHttp
{
    private const string ActorRestrictedMessage = "Only the person accepts the agreements, not a client that acts for them.";
    private const string NoAgreementsMessage = "This deployment asks for no agreements.";

    private readonly IAccessService _accessService;
    private readonly IOptionsMonitor<AgreementsOptions>? _agreementsOptions;
    private readonly JsonSerializerOptions _bodyJsonOptions;

    public AgreementsHttp(
        IAccessService accessService,
        IOptions<JsonOptions> jsonOptions,
        IOptionsMonitor<AgreementsOptions>? agreementsOptions = null)
    {
        _accessService = accessService;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
        _agreementsOptions = agreementsOptions;
    }

    private AgreementsOptions Agreements => _agreementsOptions?.CurrentValue ?? new AgreementsOptions();

    [Function(nameof(GetAgreements))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAgreements, Definitions.Tags.Access, Description = "The current agreements of the deployment: the versions of the Customer License Agreement and the Data Processing Agreement, where to read them and from when they apply, and where to read the privacy policy when the deployment names one (for a private person, who accepts no DPA). Works before the account exists. Cache-Control: no-store.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Models.CurrentAgreements), Description = "The current agreements.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The deployment asks for no agreements.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public IActionResult GetAgreements(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Agreements)]
        HttpRequestData request)
    {
        request.EnsureUser();

        // Never kept: a new version applies with the next request, and a cached 404 would hide it.
        request.SetResponseHeader("Cache-Control", "no-store");
        var options = Agreements;

        if (!options.IsConfigured)
        {
            return new NotFoundResult();
        }

        return new OkObjectResult(new Models.CurrentAgreements
        {
            CustomerLicense = Document(options.CustomerLicenseVersion!, options.CustomerLicenseUrl!, options.CustomerLicenseEffectiveFromDate),
            DataProcessing = Document(options.DataProcessingVersion!, options.DataProcessingUrl!, options.DataProcessingEffectiveFromDate),
            PrivacyPolicyUrl = string.IsNullOrWhiteSpace(options.PrivacyPolicyUrl) ? null : options.PrivacyPolicyUrl,
        });
    }

    [Function(nameof(AcceptAgreements))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.AcceptAgreements, Definitions.Tags.Access, Description = "Records that the signed-in person accepted the current agreements, for an account that exists. SignedUpAs is the capacity: the account's own when it is left out, Business for an account that accepted nothing yet. A business accepts the current CLA and DPA, a private person the current CLA. A private person who accepts as a business switches to business (the path SwitchToBusiness); a business never becomes a private person here. AgeConfirmed is not read. Accepting the same versions in the same capacity again changes nothing.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.AgreementAcceptanceRequest), Required = true, Description = "The versions of the agreements the client showed the person (GET v1/access/agreements), and the capacity when it is not the account's own.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Account), Description = "The account with its acceptance.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is missing, or it is not an acceptance of the agreements; or SignedUpAs is neither Business nor Consumer (SignUpIncomplete).")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The deployment asks for no agreements, or the account doesn't exist (NotFound).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The versions the capacity needs are not the current ones, or one is missing (AgreementVersionsOutdated): the message names the current ones; or an acceptance as a private person for a business account, or for one that accepted nothing yet (BusinessToConsumerRefused): only the operator of the platform changes a business into a private person; or the account kept changing concurrently (Conflict), try again.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly + " Through an actor, the acceptance is refused (ErrorCode ActorRestricted): only the person accepts.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> AcceptAgreements(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.AccountAgreements)]
        HttpRequestData request)
    {
        request.EnsureUser();

        // Not a role check, so it runs in every build; a ReadOnly actor never gets here (ActorRestrictionMiddleware).
        if (request.TryGetDelegatedActor(out _))
        {
            throw new AccessDeniedException(ActorRestrictedMessage, ErrorCodes.ActorRestricted);
        }

        var options = Agreements;

        if (!options.IsConfigured)
        {
            return new NotFoundObjectResult(new ErrorResponse(NoAgreementsMessage) { ErrorCode = ErrorCodes.NotFound });
        }

        var (body, invalidBody) = await request.ReadJsonBodyAsync<Models.AgreementAcceptanceRequest>(_bodyJsonOptions, "an acceptance of the agreements", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (body is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The acceptance of the agreements is missing."));
        }

        // The capacity comes from the account: what it accepted last. The service decides the refusal of a business that
        // would become a private person once more on the account it replaces, so a concurrent switch can't slip past.
        var accountId = request.GetIdentityUniqueId();
        var current = await _accessService.GetAccountAsync(accountId) ?? throw new NotFoundException($"The account '{accountId}' doesn't exist.");
        var acceptance = AgreementSignUpCheck.Accept(options, current, body);
        var account = await _accessService.AcceptAgreementsAsync(accountId, acceptance, request.GetAccessCaller());
        return new OkObjectResult(await request.WithoutDeletedTargetsAsync(account));
    }

    private static Models.AgreementDocument Document(string version, string url, DateOnly? effectiveFrom)
    {
        return new Models.AgreementDocument
        {
            Version = version,
            Url = url,
            EffectiveFrom = effectiveFrom?.ToString(AgreementsOptions.DateFormat, CultureInfo.InvariantCulture),
        };
    }
}
