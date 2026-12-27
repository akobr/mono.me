using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Agreements;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

public class AccessHttp
{
    // What a machine is told, by [UserOnly] and by the handler.
    private const string DescribingAProjectNeedsUser = "Describing a project needs a user with the Administrator role.";
    private const string ListingProjectsNeedsUser = "Listing projects needs a user.";

    private readonly IAccessService _accessService;
    private readonly ICertificateAuthorityProvider? _caProvider;
    private readonly IMachineAuthenticationPolicyStore? _policyStore;
    private readonly IUserProfileResolver? _profileResolver;
    private readonly IDeploymentAvailability _availability;
    private readonly IOrganizationPlans _plans;
    private readonly FederationOptions _federationOptions;
    private readonly UserAuthenticationOptions _authOptions;
    private readonly IOptionsMonitor<AgreementsOptions>? _agreementsOptions;
    private readonly IKeyValuePolicyStore? _keyValuePolicies;
    private readonly JsonSerializerOptions _bodyJsonOptions;
    private readonly ILogger<AccessHttp> _logger;

    public AccessHttp(
        IAccessService accessService,
        IOptions<JsonOptions> jsonOptions,
        ILogger<AccessHttp> logger,
        ICertificateAuthorityProvider? caProvider = null,
        IMachineAuthenticationPolicyStore? policyStore = null,
        IUserProfileResolver? profileResolver = null,
        IDeploymentAvailability? availability = null,
        IOptions<FederationOptions>? federationOptions = null,
        IOptions<UserAuthenticationOptions>? authOptions = null,
        IOptionsMonitor<AgreementsOptions>? agreementsOptions = null,
        IKeyValuePolicyStore? keyValuePolicies = null,
        IOrganizationPlans? plans = null)
    {
        _accessService = accessService;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
        _logger = logger;
        _caProvider = caProvider;
        _policyStore = policyStore;
        _profileResolver = profileResolver;
        _availability = availability ?? new AppSettingsAvailability();
        _plans = plans ?? UnlimitedOrganizationPlans.Instance;
        _federationOptions = federationOptions?.Value ?? new FederationOptions();
        _authOptions = authOptions?.Value ?? new UserAuthenticationOptions();
        _agreementsOptions = agreementsOptions;
        _keyValuePolicies = keyValuePolicies;
    }

    // The agreements of the deployment (section Legal), read per request.
    private AgreementsOptions Agreements => _agreementsOptions?.CurrentValue ?? new AgreementsOptions();

    [Function(nameof(GetAccount))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAccount, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Account), Description = Definitions.Descriptions.ResponseAccount)]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The account doesn't exist.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAccount(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Account)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var accountId = request.GetIdentityUniqueId();
        _logger.LogWarning("GET api/access/account call with accountId: {accountId}", accountId);
        var account = await _accessService.GetAccountAsync(accountId);

        // The stored user name against the token's (log only). Not for a delegated request, which carries the stored
        // names, nor under DEV_AUTH, whose tokens are not checked.
        if (account is not null && !request.TryGetDelegatedActor(out _) && !BearerValidationMode.DecodeWithoutValidation)
        {
            AccountUserNameCheck.LogIfChanged(_logger, account, request.GetClaims(), "account");
        }

        // The account's map without deleted targets: the clients' lists and switchers forget them at once.
        return account is null
            ? new NotFoundResult()
            : new OkObjectResult(await request.WithoutDeletedTargetsAsync(account));
    }

    [Function(nameof(PostAccount))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.CreateAccount, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Models.AccountCreate), Description = "Organization and project for the new account, the type of the organization, the description of the project, the versions of the agreements the client showed (GET v1/access/agreements), whether the account signs up as a business or as a private person, and that the person is at least 18.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(Account), Description = "Newly created account.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.BadRequest, Description = "The account already exists (no body), only one of the organization and the project is given, or a project description or an organization type is given without them, or the type is neither Personal nor Commercial (InvalidOrganizationType); or the deployment asks for the agreements, and SignedUpAs is not Business or Consumer, or AgeConfirmed is not true (SignUpIncomplete). The ErrorResponse of a body carries the code.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The deployment asks for the agreements, and the versions the answer needs are not the current ones or one is missing (AgreementVersionsOutdated): both for a business, the CLA for a private person; the message names the current ones; or a private person asks for a commercial organization (BusinessAccountRequired); or a concurrent request created the account (AccountExists), or the project (AccessPointExists).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PostAccount(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.Account)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var accountId = request.GetRegistrationAccountId(_authOptions.Provider);
        _logger.LogWarning("POST api/access/account call with accountId: {accountId}", accountId);
        var account = await _accessService.GetAccountAsync(accountId);

        if (account is not null)
        {
            return new BadRequestResult();
        }

        var (accountModel, invalidBody) = await request.ReadJsonBodyAsync<Models.AccountCreate>(_bodyJsonOptions, "an account", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        // An account without memberships is created with {}; no body at all is a mistake of the client.
        if (accountModel is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The account is missing."));
        }

        if (string.IsNullOrWhiteSpace(accountModel.Organization) != string.IsNullOrWhiteSpace(accountModel.Project))
        {
            return new BadRequestObjectResult(new ErrorResponse("The organization and the project are given together, or not at all."));
        }

        // The description goes to the project the account creates; without one, it has nowhere to go.
        if (!string.IsNullOrWhiteSpace(accountModel.ProjectDescription) && string.IsNullOrWhiteSpace(accountModel.Project))
        {
            return new BadRequestObjectResult(new ErrorResponse("A project description needs an organization and a project."));
        }

        if (accountModel.OrganizationType is not null && string.IsNullOrWhiteSpace(accountModel.Organization))
        {
            return new BadRequestObjectResult(new ErrorResponse("The type of an organization needs an organization and a project."));
        }

        // Creating the account accepts the agreements: the answer and the age, then only the current versions, recorded
        // with it. A deployment that asks for none ignores all of them.
        var agreements = Agreements;
        var agreement = agreements.IsConfigured
            ? AgreementSignUpCheck.SignUp(agreements, SignUpOf(accountModel), AgreementAcceptancePaths.Organization)
            : null;

        var (userName, name) = await request.GetIdentityProfileAsync(_profileResolver);
        var internalAccountModel = new AccountCreate
        {
            IdentityId = accountId,
            UserName = userName,
            Name = name,
            Organization = accountModel.Organization,
            Project = accountModel.Project,
            ProjectDescription = accountModel.ProjectDescription,
            OrganizationType = accountModel.OrganizationType,
            Agreement = agreement,
        };
        account = await _accessService.CreateAccountAsync(internalAccountModel, request.GetAccessCaller());

        return new OkObjectResult(account);
    }

    [Function(nameof(GetAccessPoints))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAccessPoints, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<AccessPoint>), Description = "The list of all manageable organizations and projects. The access points where the account is Admin or Owner.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAccessPoints(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.AccessPoints)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var accountId = request.GetIdentityUniqueId();
        _logger.LogWarning("GET api/access/points call with accountId: {accountId}", accountId);
        var points = await _accessService.GetAccessPointsAsync(accountId);
        return new OkObjectResult(points);
    }

    [Function(nameof(GetAccessPoint))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetAccessPoint, Definitions.Tags.Access, Description = "An organization or a project, with its members and policies, and for a project its description and settings (the defaults, Version 0, when none were set). Needs a user with the Administrator role.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The key of requested access point.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The access point (organization or project).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetAccessPoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.AccessPoint)]
        HttpRequestData request,
        string key)
    {
        var pointKey = key.Trim().ToLowerInvariant();
        // TODO: [P2] check if pointKey is valid and expected format
        await request.CheckUserAccessToAsync(_accessService, pointKey, AccountRole.Administrator);
        var point = await _accessService.GetAccessPointAsync(pointKey);
        return new OkObjectResult(point);
    }

    [Function(nameof(PostAccessPoints))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.CreateAccessPoint, Definitions.Tags.Access, Description = "Creates a project, and its organization when it is new; the caller owns both. A new organization is Personal or Commercial (OrganizationType): without a type, a private person gets a personal one and everybody else a commercial one. An account has one personal organization.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(AccessPointCreate), Description = "An organization or project to create, the type of a new organization, and the description of the project.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The created access point (organization or project).")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The body is missing or no access point, a name is not valid (InvalidName), or the type is neither Personal nor Commercial, or not the one an existing organization has (InvalidOrganizationType).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The project exists already, or the name of the organization or the project was purged and is not free yet (AccessPointExists); or a deleted project has the name (ProjectDeleted; Details hold the deletion): restore it, or wait until it is purged; or the account has a personal organization already (PersonalOrganizationExists), the message names it; or a private person asks for a commercial organization (BusinessAccountRequired); or the organization or the account changed concurrently twice in a row (Conflict), try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PostAccessPoints(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.AccessPoints)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var accountId = request.GetIdentityUniqueId();
        _logger.LogInformation("POST api/access/points call with accountId: {accountId}", accountId);
        var (pointModel, invalidBody) = await request.ReadJsonBodyAsync<AccessPointCreate>(_bodyJsonOptions, "an access point", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (pointModel is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The access point is missing."));
        }

        // The caller owns what they create; clients do not send the owner.
        pointModel = pointModel with { OwnerId = accountId };
        var point = await _accessService.CreateAccessPointAsync(pointModel, request.GetAccessCaller());
        return new OkObjectResult(point);
    }

    [Function(nameof(PutAccessPoint))]
    [UserOnly(DescribingAProjectNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Access.UpdateAccessPoint, Definitions.Tags.Access, Description = "Sets the description of a project, trimmed; a blank one clears it. Needs a user with the Administrator role.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The key of the project (organization.project).")]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(AccessPointUpdate), Description = "The new description; empty or no body clears it.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The updated project.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The key is not organization.project, or the body is not a project update.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The project doesn't exist.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The project changed concurrently twice in a row (Conflict); try again.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PutAccessPoint(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Access.V1.AccessPoint)]
        HttpRequestData request,
        string key)
    {
        request.EnsureUser(DescribingAProjectNeedsUser);
        var pointKey = key.Trim().ToLowerInvariant();
        await request.CheckUserAccessToAsync(_accessService, pointKey, AccountRole.Administrator);

        // Only a project has a description.
        if (!TrySplitProjectKey(pointKey, out _, out _, out var badRequestResult))
        {
            return badRequestResult;
        }

        var (model, invalidBody) = await request.ReadJsonBodyAsync<AccessPointUpdate>(_bodyJsonOptions, "a project update", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        // Without a body, the description is cleared, as for views.
        var point = await _accessService.UpdateAccessPointAsync(pointKey, model ?? new AccessPointUpdate(), request.GetAccessCaller());
        return new OkObjectResult(point);
    }

    [Function(nameof(GetProjects))]
    [UserOnly(ListingProjectsNeedsUser)]
    [OpenApiOperation(Definitions.RouteIds.Access.GetProjects, Definitions.Tags.Access, Description = "Every project where the caller has a role, with the role, the description and the settings (the defaults, Version 0, when none were set), ordered by key. The members and the policies of a project are not included.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<ProjectSummary>), Description = "The caller's projects.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The account doesn't exist.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetProjects(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Projects)]
        HttpRequestData request)
    {
        request.EnsureUser(ListingProjectsNeedsUser);
        var accountId = request.GetIdentityUniqueId();
        var projects = await _accessService.GetProjectsAsync(accountId);
        return new OkObjectResult(projects);
    }

    [Function(nameof(PostGrantPermission))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GrantUserAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Permission), Description = "The requested permission to grant.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The affected access point (organization or project).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenRoleGrant)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PostGrantPermission(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.Grant)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var (permissionModel, invalidBody) = await request.ReadJsonBodyAsync<Permission>(_bodyJsonOptions, "a permission", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (!TryValidatePermission(permissionModel, out var badRequestResult))
        {
            return badRequestResult;
        }

        EnsureActorMayGrantRole(request, permissionModel.Role);
        // A role change, a member removal or a credential given out needs a recent sign-in (Auth:StepUp): 401 otherwise.
        request.EnsureRecentSignIn();

        var accountId = request.GetIdentityUniqueId();
        permissionModel = permissionModel with { CreatedById = accountId };
        await _accessService.GrantPermissionAsync(permissionModel, request.GetAccessCaller());
        var point = await _accessService.GetAccessPointAsync(permissionModel.AccessPointKey);
        return new OkObjectResult(point);
    }

    [Function(nameof(PostRevokePermission))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.RevokeUserAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(Permission), Description = "The requested permission to revoke.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(AccessPoint), Description = "The affected access point (organization or project).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PostRevokePermission(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.Revoke)]
        HttpRequestData request)
    {
        request.EnsureUser();
        var (permissionModel, invalidBody) = await request.ReadJsonBodyAsync<Permission>(_bodyJsonOptions, "a permission", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (!TryValidatePermission(permissionModel, out var badRequestResult))
        {
            return badRequestResult;
        }

        // A role change, a member removal or a credential given out needs a recent sign-in (Auth:StepUp): 401 otherwise.
        request.EnsureRecentSignIn();

        var accountId = request.GetIdentityUniqueId();
        permissionModel = permissionModel with { CreatedById = accountId };
        await _accessService.RevokePermissionAsync(permissionModel, request.GetAccessCaller());
        var point = await _accessService.GetAccessPointAsync(permissionModel.AccessPointKey);
        return new OkObjectResult(point);
    }

    [Function(nameof(GetMachines))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetMachineAccesses, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<MachineAccess>), Description = "The list of machine accesses for the project.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetMachines(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Machines)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Contributor);

        var machineAccesses = await _accessService.GetMachineAccessesAsync(organization, project);
        return new OkObjectResult(machineAccesses
            .Select(machineAccess => FederationHttp.WithTokenEndpoint(machineAccess, request, _federationOptions, organization, project))
            .ToList());
    }

    [Function(nameof(GetMachine))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetMachineAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.IdMachine)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(MachineAccess), Description = "The machine access.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetMachine(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.Machine)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Contributor);

        if (!MachineIds.IsValid(id))
        {
            return new BadRequestObjectResult(new ErrorResponse { Message = Definitions.Errors.InvalidMachineId });
        }

        var machineAccess = await _accessService.GetMachineAccessAsync(organization, project, id);

        return machineAccess is null
            ? new NotFoundResult()
            : new OkObjectResult(FederationHttp.WithTokenEndpoint(machineAccess, request, _federationOptions, organization, project));
    }

    [Function(nameof(PostMachines))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.CreateMachineAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(MachineAccessCreate), Description = "An organization or project to create.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(MachineAccess), Description = "The created access point (organization or project).")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequestMachineAccessCreate)]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenMachineScopes)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictMachineAccessCreate)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedMachineAccess)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PostMachines(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.Machines)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Contributor);
        var (machineModel, invalidBody) = await request.ReadJsonBodyAsync<MachineAccessCreate>(_bodyJsonOptions, "a machine", RequestBodyLimits.FederationRules);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (machineModel is null)
        {
            return new BadRequestObjectResult(new ErrorResponse("The machine is missing."));
        }

        // The annotation restriction is stored in its canonical form; blank means the whole project.
        if (!MachineAnnotationRestriction.TryNormalize(machineModel.AnnotationKey, out var annotationKey))
        {
            return new BadRequestObjectResult(new ErrorResponse($"Invalid annotation key: {machineModel.AnnotationKey}") { ErrorCode = ErrorCodes.InvalidKey });
        }

        // The JSON reads integers as enum values too, so [99] gets here.
        if (MachineScopes.FindUndefined(machineModel.Scopes) is { } undefined)
        {
            return new BadRequestObjectResult(new ErrorResponse($"The machine scope {undefined:D} doesn't exist."));
        }

        // Write implies read, completed once, here: the stored list holds both, so every check needs one scope.
        var scopes = MachineScopes.WithImpliedReads(machineModel.Scopes);

        // A missing list, an empty one and management scopes alone are refused: a management scope grants nothing
        // without the runtime scope of its operation.
        if (!scopes.Any(MachineScopes.IsRuntime))
        {
            return new BadRequestObjectResult(new ErrorResponse("A machine needs at least one runtime scope: AnnotationRead, AnnotationWrite, ConfigurationRead, ConfigurationWrite, SecretsRead or SecretsWrite."));
        }

        // Secrets scopes need ContributorWithSecrets and management scopes an Administrator; a Contributor gives the rest.
        await EnsureRoleForMachineScopesAsync(request, _accessService, organization, project, scopes);
        EnsureActorMayGiveOutSecretReads(request, scopes);

        // Before the try below: its mapping would drop the challenge header.
        request.EnsureRecentSignIn();

        // TODO: [P1] hide the model from the client
        machineModel = machineModel with
        {
            Organization = organization,
            Project = project,
            AnnotationKey = annotationKey,
            Scopes = scopes,
        };

        try
        {
            var machineAccess = await _accessService.CreateMachineAccessAsync(machineModel, request.GetAccessCaller());
            return new OkObjectResult(FederationHttp.WithTokenEndpoint(machineAccess, request, _federationOptions, organization, project));
        }
        catch (MachineAccessNotSupportedException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }
    }

    [Function(nameof(PutMachine))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.ResetMachineAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.IdMachine)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(MachineAccess), Description = "The restarted machine access.")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenMachineScopes)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The machine id is not valid, or the machine has no key to reset: a Federated or Certificate machine (MachineAccessNotSupported).")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The machine doesn't exist, it was deleted during its reset, or it has no API key because it is being deleted or its creation failed (NotFound).")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictMachineAccessReset)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedMachineAccess)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PutMachine(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Access.V1.Machine)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Contributor);

        if (!MachineIds.IsValid(id))
        {
            return new BadRequestObjectResult(new ErrorResponse { Message = Definitions.Errors.InvalidMachineId });
        }

        // A new secret gives out the machine's scopes, so the reset needs the role they need.
        var machine = await EnsureRoleForMachineScopesAsync(request, _accessService, organization, project, id);

        // A missing machine is refused before the step-up, which a new sign-in cannot fix; the service answers the same
        // for a machine deleted after this read.
        if (machine is null)
        {
            throw new NotFoundException($"The machine access {id} has not been found.");
        }

        EnsureActorMayGiveOutSecretReads(request, machine.Scopes);

        // A new secret is a credential given out (Auth:StepUp); before the try, whose mapping would drop the header.
        request.EnsureRecentSignIn();

        try
        {
            var machineAccess = await _accessService.ResetMachineAccessAsync(organization, project, id, request.GetAccessCaller());
            return new OkObjectResult(machineAccess);
        }
        catch (MachineAccessNotSupportedException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }
    }

    [Function(nameof(DeleteMachine))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.DeleteMachineAccess, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.IdMachine)]
    [OpenApiResponseWithoutBody(HttpStatusCode.OK, Description = "Acknowledge of the deletion.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The machine id is not valid.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The machine access doesn't exist.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenMachineScopes)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedMachineAccess)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> DeleteMachine(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Access.V1.Machine)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Contributor);

        if (!MachineIds.IsValid(id))
        {
            return new BadRequestObjectResult(new ErrorResponse { Message = Definitions.Errors.InvalidMachineId });
        }

        // Deleting a machine stops whatever runs with its scopes, so it needs the role they need, as the reset does.
        await EnsureRoleForMachineScopesAsync(request, _accessService, organization, project, id);

        var isSuccess = await _accessService.DeleteMachineAccessAsync(organization, project, id, request.GetAccessCaller());

        return isSuccess
            ? new OkResult()
            : new NotFoundResult();
    }

    [Function(nameof(GetCertificateAuthority))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Access.GetCertificateAuthority, Definitions.Tags.Access)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, "application/x-pem-file", typeof(string), Description = "The CA public certificate in PEM format.")]
    [OpenApiResponseWithBody(HttpStatusCode.NotFound, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The deployment has no certificate authority: it turns client certificates off, or it hasn't issued one yet.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetCertificateAuthority(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.CertificateAuthority)]
        HttpRequestData request)
    {
        // This endpoint is unauthenticated — the CA public certificate is not a secret. So it only reads: issuing the
        // first certificate creates the authority, never this call.
        if (_caProvider is null || !_availability.Current.MachineAuthentication.AllowsCertificates())
        {
            return new NotFoundObjectResult(new ErrorResponse("This deployment doesn't use client certificates, so it has no certificate authority.")
            {
                ErrorCode = ErrorCodes.NotFound,
            });
        }

        var material = await _caProvider.FindActiveAsync();

        if (material is null)
        {
            return new NotFoundObjectResult(new ErrorResponse("The certificate authority doesn't exist yet. Issuing the first certificate of a machine creates it.")
            {
                ErrorCode = ErrorCodes.NotFound,
            });
        }

        var pem = material.Certificate.ExportCertificatePem();
        return new ContentResult { Content = pem, ContentType = "application/x-pem-file", StatusCode = 200 };
    }

    [Function(nameof(GetMachineAuthentication))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetMachineAuthentication, Definitions.Tags.Access, Description = "The machine credential kinds the project enables, the default kind and the default certificate lifetime of new machines. Without a stored policy the deployment defaults apply. Every property is filled, except when the deployment turned off every kind of the project: EnabledCredentialKinds is then empty and CredentialKind is missing.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The key of the access point (organization.project).")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(MachineAuthenticationPolicy), Description = "The machine authentication policy of the project.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The key is not organization.project.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> GetMachineAuthentication(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.MachineAuthentication)]
        HttpRequestData request,
        string key)
    {
        var pointKey = key.Trim().ToLowerInvariant();

        // Contributors create machines, so they read the kinds and the default lifetime too.
        await request.CheckUserAccessToAsync(_accessService, pointKey, AccountRole.Contributor);

        if (!TrySplitProjectKey(pointKey, out var organization, out var project, out var badRequestResult))
        {
            return badRequestResult;
        }

        // The stored policy, not an instance's cached copy: the settings show it next to which machines get secrets.
        var stored = _policyStore is null ? null : await _policyStore.GetCurrentAsync(organization, project);
        return new OkObjectResult(MachineAuthenticationPolicies.Resolve(stored, _availability.Current.MachineAuthentication));
    }

    [Function(nameof(PutMachineAuthentication))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.SetMachineAuthentication, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Key, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The key of the access point (organization.project).")]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(MachineAuthenticationPolicy), Description = "The machine authentication policy to set: the enabled credential kinds, the default kind (one of them; the first enabled kind when null) and the default certificate lifetime (the deployment default when null). A policy with only CredentialKind enables that one kind.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(MachineAuthenticationPolicy), Description = "The updated machine authentication policy, with every property filled.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "No kind is enabled, a kind doesn't exist, the default kind is not enabled, or the certificate lifetime is out of the deployment's bounds.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenMachineAuthentication)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictMachineAuthentication)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public async Task<IActionResult> PutMachineAuthentication(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Put, Route = Definitions.Routes.Access.V1.MachineAuthentication)]
        HttpRequestData request,
        string key)
    {
        var pointKey = key.Trim().ToLowerInvariant();
        await request.CheckUserAccessToAsync(_accessService, pointKey, AccountRole.Administrator);

        if (_policyStore is null)
        {
            return new StatusCodeResult((int)HttpStatusCode.NotImplemented);
        }

        if (!TrySplitProjectKey(pointKey, out var organization, out var project, out var badRequestResult))
        {
            return badRequestResult;
        }

        var (policy, invalidBody) = await request.ReadJsonBodyAsync<MachineAuthenticationPolicy>(_bodyJsonOptions, "a machine authentication policy", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (MachineAuthenticationPolicies.Validate(policy, _availability.Current.MachineAuthentication) is { } invalid)
        {
            return new BadRequestObjectResult(new ErrorResponse(invalid));
        }

        // Validate refuses a missing policy, so there is one here.
        var normalized = MachineAuthenticationPolicies.Normalize(policy!);
        var stored = await _policyStore.GetCurrentAsync(organization, project);

        // Also of the kinds the project has, which the body may leave out: one that the deployment turns off is kept below.
        var kinds = normalized.EnabledCredentialKinds!.Union(MachineAuthenticationPolicies.GetEnabledKinds(stored, _availability.Current.MachineAuthentication));
        var offered = (await _availability.GetForAsync(kinds, request.FunctionContext.CancellationToken)).MachineAuthentication;

        if (MachineAuthenticationPolicies.FindNotOffered(normalized, stored, offered) is { } notOffered)
        {
            throw FeatureErrors.NotOffered(notOffered);
        }

        // Only what the project enables with this save needs the plan: an unrelated change works also after a kind left it,
        // and the machines of that kind go on until their time is over.
        var had = MachineAuthenticationPolicies.GetEnabledKinds(stored, offered);

        foreach (var added in normalized.EnabledCredentialKinds!.Except(had))
        {
            await _plans.EnsureIncludedAsync(organization, added, request.FunctionContext.CancellationToken);
        }

        // The kinds of the project that the deployment has turned off stay stored, whatever the body says about them. For
        // these, and for a kind that needs no plan because the project has it, what was read must still be stored at the
        // write: a change made meanwhile would be undone, and could bring back a kind that isn't in the plan.
        var kept = MachineAuthenticationPolicies.GetKeptKinds(policy!, stored, offered);
        var updated = normalized.Keep(kept);
        var isBasedOnStored = kept.Count > 0
            || normalized.EnabledCredentialKinds!.Intersect(had).Any(kind => PlatformFeatures.IsDecidedByPlan(PlatformFeatures.Of(kind)));
        var compared = await EnsureActorMayEnableMachinesAsync(request, organization, project, stored, updated, offered)
            ?? (isBasedOnStored ? new MachineAuthenticationPrecondition(stored ?? new MachineAuthenticationPolicy()) : null);
        await _policyStore.SetAsync(organization, project, updated, request.GetAccessCaller(), compared);
        return new OkObjectResult(MachineAuthenticationPolicies.Resolve(updated, offered));
    }

    // The creator of a machine can use its credentials, so whatever gives them out or redirects them (reset, the
    // federation rules) needs the role the stored scopes need, and so does the delete, which takes them away from what
    // runs with them. One point read, whose machine is returned; a missing machine is left to the route, which answers
    // as before.
    internal static async Task<MachineAccess?> EnsureRoleForMachineScopesAsync(
        HttpRequestData request,
        IAccessService accessService,
        string organization,
        string project,
        string id)
    {
        var machine = await accessService.GetMachineAccessAsync(organization, project, id);

        if (machine is not null)
        {
            await EnsureRoleForMachineScopesAsync(request, accessService, organization, project, machine.Scopes);
        }

        return machine;
    }

    // An actor under NoSecretReveal may not give out what reads secrets: the credentials of a new or reset machine with a
    // Secrets scope, or its tokens through new federation rules (SecretsWrite brings SecretsRead). Not a role check, so it
    // runs in every build, DEV_AUTH included; called after the role check, so a user without the role still gets
    // AccessDenied. Deleting such a machine gives nothing out and is not refused.
    internal static void EnsureActorMayGiveOutSecretReads(HttpRequestData request, IEnumerable<MachineScope> scopes)
    {
        if (request.HasActorRestriction(ActorRestrictions.NoSecretReveal) && scopes.Any(MachineScopes.IsSecrets))
        {
            throw KeyValueErrors.ActorRestricted();
        }
    }

    // Nor may such an actor give a person secret reads: granting a role that reads secrets (ContributorWithSecrets or
    // higher), directly, by a member's role change or by an invitation, is refused; lower roles stay allowed. Not a role
    // check, so it runs in every build, DEV_AUTH included; the service checks the caller's role after it.
    internal static void EnsureActorMayGrantRole(HttpRequestData request, AccountRole role)
    {
        if (role >= AccountRole.ContributorWithSecrets && request.HasActorRestriction(ActorRestrictions.NoSecretReveal))
        {
            throw KeyValueErrors.ActorRestricted();
        }
    }

    // A machine's scopes may not exceed what its creator may do or grant: a management scope needs an Administrator,
    // a secrets scope ContributorWithSecrets, and the Contributor check of the route covers the rest. A user role
    // check, so Debug builds (DEV_AUTH) skip it.
    internal static async Task EnsureRoleForMachineScopesAsync(
        HttpRequestData request,
        IAccessService accessService,
        string organization,
        string project,
        IReadOnlyList<MachineScope> scopes)
    {
        var role = GetRoleForMachineScopes(scopes);

        if (role > AccountRole.Contributor)
        {
            await request.CheckUserAccessToProjectAsync(accessService, organization, project, role);
        }
    }

    // An actor under NoSecretReveal may not let machines in that get secrets: a credential kind it enables is refused when
    // the project gives secrets to machines of that kind (SecretDelivery) and has one with a Secrets scope. Without such a
    // machine nothing is given out, because the actor can't create one either. Not a role check, so it runs in every
    // build, DEV_AUTH included, after the role check. It returns what it compared, for a write that fails when the policy or
    // the choice of the machines that get secrets (SecretDeliveryKinds) is another meanwhile; null without the restriction.
    // The list of the machines is not part of it: they are stored in another container, so no write can hold to both. A
    // machine stored meanwhile is no gap: the person who creates it could do so after this change too, with the same result.
    private async Task<MachineAuthenticationPrecondition?> EnsureActorMayEnableMachinesAsync(
        HttpRequestData request,
        string organization,
        string project,
        MachineAuthenticationPolicy? storedPolicy,
        MachineAuthenticationPolicy requested,
        MachineAuthenticationOptions options)
    {
        if (!request.HasActorRestriction(ActorRestrictions.NoSecretReveal))
        {
            return null;
        }

        var stored = storedPolicy ?? new MachineAuthenticationPolicy();
        var current = MachineAuthenticationPolicies.Resolve(stored, options);
        var delivery = _keyValuePolicies is null
            ? []
            : (await _keyValuePolicies.GetCurrentAsync(organization, project, request.FunctionContext.CancellationToken)).SecretDeliveryKinds;
        var gained = MachineAuthenticationPolicies.Resolve(requested, options).EnabledCredentialKinds!
            .Where(kind => !current.IsEnabled(kind) && SecretDelivery.Accepts(delivery, kind))
            .ToHashSet();
        var compared = new MachineAuthenticationPrecondition(stored, delivery);

        if (gained.Count < 1)
        {
            return compared;
        }

        var machines = await _accessService.GetMachineAccessesAsync(organization, project);

        if (machines.Any(machine => gained.Contains(machine.CredentialKind) && machine.Scopes.Any(MachineScopes.IsSecrets)))
        {
            throw KeyValueErrors.ActorMayNotWidenSecretDelivery();
        }

        return compared;
    }

    // The members of a new account that its acceptance of the agreements reads.
    private static Models.AgreementAcceptanceRequest SignUpOf(Models.AccountCreate model)
    {
        return new Models.AgreementAcceptanceRequest
        {
            CustomerLicenseVersion = model.CustomerLicenseVersion,
            DataProcessingVersion = model.DataProcessingVersion,
            SignedUpAs = model.SignedUpAs,
            AgeConfirmed = model.AgeConfirmed,
        };
    }

    private static AccountRole GetRoleForMachineScopes(IReadOnlyList<MachineScope> scopes)
    {
        if (scopes.Any(MachineScopes.IsManagement))
        {
            return AccountRole.Administrator;
        }

        return scopes.Any(MachineScopes.IsSecrets)
            ? AccountRole.ContributorWithSecrets
            : AccountRole.Contributor;
    }

    private static bool TrySplitProjectKey(
        string pointKey,
        out string organization,
        out string project,
        [NotNullWhen(false)] out IActionResult? badRequestResult)
    {
        var segments = pointKey.Split('.', 2);

        if (segments.Length < 2)
        {
            organization = project = string.Empty;
            badRequestResult = new BadRequestObjectResult(new ErrorResponse { Message = "Access point key must be in organization.project format." });
            return false;
        }

        organization = segments[0];
        project = segments[1];
        badRequestResult = null;
        return true;
    }

    private static bool TryValidatePermission([NotNullWhen(true)] Permission? model, [NotNullWhen(false)] out IActionResult? badRequestResult)
    {
        var message = model switch
        {
            null => "The permission is missing.",
            { Role: AccountRole.None } => "The role None can't be granted or revoked.",
            { AccountId: var targetId } when string.IsNullOrWhiteSpace(targetId) => "The target account is missing.",
            { AccessPointKey: var pointKey } when string.IsNullOrWhiteSpace(pointKey) => "The access point key is missing.",
            _ => null,
        };

        badRequestResult = message is null
            ? null
            : new BadRequestObjectResult(new ErrorResponse(message));
        return message is null;
    }
}
