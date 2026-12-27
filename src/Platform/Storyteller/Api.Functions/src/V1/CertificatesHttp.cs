using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

public class CertificatesHttp
{
    private readonly IAccessService _accessService;
    private readonly ICertificateRenewalService? _renewalService;
    private readonly SharedCertificateService? _sharedCertService;
    private readonly JsonSerializerOptions _bodyJsonOptions;
    private readonly ILogger<CertificatesHttp> _logger;

    public CertificatesHttp(
        IAccessService accessService,
        IOptions<JsonOptions> jsonOptions,
        ILogger<CertificatesHttp> logger,
        ICertificateRenewalService? renewalService = null,
        SharedCertificateService? sharedCertService = null)
    {
        _accessService = accessService;
        _bodyJsonOptions = jsonOptions.Value.JsonSerializerOptions;
        _logger = logger;
        _renewalService = renewalService;
        _sharedCertService = sharedCertService;
    }

    // No [OpenApiSecurity]: an attribute cannot write {mtls, apiKey}, so MachineSecurityRequirementDocumentFilter writes
    // both requirements of the renewal (OperationAccess.CertificateRenewal).
    [Function(nameof(PostRenewCertificate))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Access.RenewMachineCertificate, Definitions.Tags.Access)]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Id, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.IdMachine)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(CertificateRenewalResult), Description = "The renewal result with the new certificate or an already-renewed message.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.BadRequest, Description = "Not in renewal window.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = "Machine identity mismatch, missing certificate, or a machine of a deleted project or organization.")]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The plan of the organization doesn't include certificates any more, and the time of its existing machines is over (ErrorCode FeatureNotInPlan).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "Machine access not found.")]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "The machine was changed concurrently, so nothing was renewed and the presented certificate is still the current one (Conflict); retry.")]
    public async Task<IActionResult> PostRenewCertificate(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.MachineCertificateRenew)]
        HttpRequestData request,
        string organization,
        string project,
        string id)
    {
        // The machine must be authenticated by its own certificate.
        if (!request.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.MachineIdentity, out var identity)
            || identity is not string machineId)
        {
            return new UnauthorizedResult();
        }

        // Route {id} must match the authenticated machine identity.
        if (!string.Equals(machineId, id, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Renewal attempt: route id {RouteId} does not match authenticated identity {MachineId}",
                id,
                machineId);
            return new UnauthorizedResult();
        }

        // The route must name the project the certificate was issued for, exactly (424-241), before the renewal service.
        if (!MachineCredentialScope.IsIssuedFor(request.FunctionContext, organization, project))
        {
            _logger.LogWarning(
                "Renewal attempt: the machine {MachineId} asks for the project {Organization}.{Project}, which its credentials were not issued for",
                machineId,
                organization,
                project);
            return new UnauthorizedResult();
        }

        // Get the presenting certificate's thumbprint (set by middleware).
        if (!request.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.PresentingCertificateThumbprint, out var thumbObj)
            || thumbObj is not string presentingThumbprint)
        {
            return new UnauthorizedResult();
        }

        if (_renewalService is null)
        {
            return new StatusCodeResult((int)HttpStatusCode.NotImplemented);
        }

        var result = await _renewalService.RenewAsync(organization, project, id, presentingThumbprint, request.GetAccessCaller());

        // The body is the CertificateRenewalResult the OpenAPI document declares (Outcome, Pkcs12 in base64, Password,
        // Thumbprint, LastRenewalAt, Message), which the SDKs read; nulls are left out. A refusal is an ErrorResponse
        // with its code, so a client can tell a renewal before the window from a certificate that is not the current one.
        return result.Outcome switch
        {
            CertificateRenewalOutcome.Success => new OkObjectResult(new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.Success,
                Pkcs12 = result.Pkcs12,
                Password = result.Password,
                Thumbprint = result.Thumbprint,
                LastRenewalAt = result.LastRenewalAt,
            }),
            CertificateRenewalOutcome.AlreadyRenewed => new OkObjectResult(new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.AlreadyRenewed,
                Message = result.Message,
                LastRenewalAt = result.LastRenewalAt,
            }),
            CertificateRenewalOutcome.NotInRenewalWindow => new BadRequestObjectResult(new ErrorResponse
            {
                Message = result.Message ?? "Not in renewal window.",
                ErrorCode = ErrorCodes.NotInRenewalWindow,
            }),
            CertificateRenewalOutcome.NotFound => new NotFoundObjectResult(new ErrorResponse
            {
                Message = result.Message ?? "Machine access not found.",
                ErrorCode = ErrorCodes.NotFound,
            }),

            // a machine of a deleted target: 401 without a body, as the handler's other refusals of a machine
            CertificateRenewalOutcome.Refused => new UnauthorizedResult(),
            _ => new StatusCodeResult((int)HttpStatusCode.InternalServerError),
        };
    }

    [Function(nameof(GetSharedCertificates))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.GetSharedCertificates, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(IEnumerable<SharedCertificate>), Description = "The list of shared certificates for the project.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    public async Task<IActionResult> GetSharedCertificates(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Access.V1.SharedCertificates)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Administrator);

        if (_sharedCertService is null)
        {
            return new StatusCodeResult((int)HttpStatusCode.NotImplemented);
        }

        var certificates = await _sharedCertService.ListAsync(organization, project);
        return new OkObjectResult(certificates);
    }

    [Function(nameof(PostSharedCertificate))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.IssueSharedCertificate, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiRequestBody(Definitions.ContentTypes.Json, typeof(SharedCertificateCreate), Description = "The label and optional lifetime for the shared certificate.")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(SharedCertificate), Description = "The issued shared certificate with PKCS#12 data.")]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = "An invalid label, or the project does not enable CertificateAndApiKey, which shared certificates belong to (MachineAccessNotSupported).")]
    [OpenApiResponseWithBody(HttpStatusCode.Unauthorized, Definitions.ContentTypes.Json, typeof(ErrorResponse), CustomHeaderType = typeof(StepUpChallengeHeaders), Description = Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Conflict, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseConflictSharedCertificate)]
    public async Task<IActionResult> PostSharedCertificate(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Post, Route = Definitions.Routes.Access.V1.SharedCertificates)]
        HttpRequestData request,
        string organization,
        string project)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Administrator);

        if (_sharedCertService is null)
        {
            return new StatusCodeResult((int)HttpStatusCode.NotImplemented);
        }

        var (model, invalidBody) = await request.ReadJsonBodyAsync<SharedCertificateCreate>(_bodyJsonOptions, "a shared certificate", RequestBodyLimits.Control);

        if (invalidBody is not null)
        {
            return invalidBody;
        }

        if (model is null)
        {
            return new BadRequestObjectResult(new ErrorResponse { Message = "The shared certificate is missing." });
        }

        if (!CertificateIdentity.IsValidSpiffePathSegment(model.Label))
        {
            return new BadRequestObjectResult(new ErrorResponse { Message = "Invalid certificate label. Only letters, digits, hyphens, underscores, and dots are allowed." });
        }

        try
        {
            // A project that does not allow shared certificates is refused before the step-up: a new sign-in cannot fix it.
            await _sharedCertService.EnsureIssuableAsync(organization, project);
        }
        catch (MachineAccessNotSupportedException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }

        // The answer is a credential, its private key and password (Auth:StepUp); before the try, which drops the header.
        request.EnsureRecentSignIn();

        try
        {
            var certificate = await _sharedCertService.IssueAsync(organization, project, model.Label, model.LifetimeDays, request.GetAccessCaller());
            return new OkObjectResult(certificate);
        }
        catch (MachineAccessNotSupportedException exception)
        {
            return ErrorResponseMapping.ToActionResult(exception);
        }
    }

    [Function(nameof(DeleteSharedCertificate))]
    [UserOnly]
    [OpenApiOperation(Definitions.RouteIds.Access.RevokeSharedCertificate, Definitions.Tags.Access)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.Thumbprint, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = "The thumbprint of the shared certificate to revoke.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.OK, Description = "The shared certificate was revoked.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The shared certificate was not found.")]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorizedUserOnly)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenUserOnly)]
    public async Task<IActionResult> DeleteSharedCertificate(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Delete, Route = Definitions.Routes.Access.V1.SharedCertificate)]
        HttpRequestData request,
        string organization,
        string project,
        string thumbprint)
    {
        await request.CheckUserAccessToProjectAsync(_accessService, organization, project, AccountRole.Administrator);

        if (_sharedCertService is null)
        {
            return new StatusCodeResult((int)HttpStatusCode.NotImplemented);
        }

        var revoked = await _sharedCertService.RevokeAsync(organization, project, thumbprint, request.GetAccessCaller());

        return revoked
            ? new OkResult()
            : new NotFoundResult();
    }
}
