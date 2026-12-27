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

// What belongs to an organization as a whole and not to one of its projects: its type.
public class OrganizationsHttp
{
    private const string ActorRestrictedMessage = "Only the person changes the type of an organization, not a client that acts for them.";
    private const string NotAnOrganizationMessage = "Only an organization has a type: the key is the name of the organization.";

    private readonly IAccessService _accessService;
    private readonly JsonSerializerOptions _bodyJsonOptions;

    public OrganizationsHttp(IAccessService accessService, IOptions<JsonOptions> jsonOptions)
    {
        _accessService = accessService;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
    }

    [Function(nameof(SetOrganizationType))]
    [OpenApiOperation(Definitions.RouteIds.Access.SetOrganizationType, Definitions.Tags.Access, Description = "Makes a personal organization a commercial one. Needs a user with the Owner role, whose account is a business one, and ends the personal plan of the organization. The type the organization has already changes nothing. Only the operator of the platform makes a commercial organization personal.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The name of the organization.")]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.OrganizationTypeUpdate), Required = true, Description = "The new type: Commercial.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The organization with its type.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The key is not an organization, the body is missing or no type update, or the type is neither Personal nor Commercial (InvalidOrganizationType).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly + " Through an actor, the change is refused (ErrorCode ActorRestricted): only the person changes the type.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The organization doesn't exist.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The account signed up as a private person (BusinessAccountRequired): it accepts the agreements as a business first (AcceptAgreements); or the organization is commercial and the type is Personal (OrganizationTypeChangeRefused): only the operator of the platform changes it back; or the organization changed concurrently twice in a row (Conflict), try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> SetOrganizationType(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Access.V1.OrganizationType)]
        HttpRequestData request,
        string key)
    {
        request.EnsureUser("Changing the type of an organization needs a user with the Owner role.");

        // Not a role check, so it runs in every build: it changes the plan, and what the person agreed to applies to it.
        if (request.TryGetDelegatedActor(out _))
        {
            throw new AccessDeniedException(ActorRestrictedMessage, ErrorCodes.ActorRestricted);
        }

        var organization = key.Trim().ToLowerInvariant();
        await request.CheckUserAccessToAsync(_accessService, organization, AccountRole.Owner);

        if (organization.Contains('.'))
        {
            return new BadRequestObjectResult(new ErrorResponse(NotAnOrganizationMessage));
        }

        var (model, invalidBody) = await request.ReadJsonBodyAsync<Models.OrganizationTypeUpdate>(_bodyJsonOptions, "a type of an organization", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (model is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The type of the organization is missing."));
        }

        var point = await _accessService.SetOrganizationTypeAsync(organization, model.Type, request.GetAccessCaller());
        return new OkObjectResult(point);
    }
}
