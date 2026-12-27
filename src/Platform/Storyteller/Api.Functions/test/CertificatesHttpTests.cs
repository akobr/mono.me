using System.Net;
using System.Security.Claims;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Features;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class CertificatesHttpTests
{
    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // Without the shared certificate service, the body is never read.
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{ "Label": "build-agent" }""")]
    public async Task PostSharedCertificate_WithoutTheService_IsNotImplementedWhateverTheBody(string body)
    {
        var http = CreateHttp(sharedCertService: null);

        var result = await http.PostSharedCertificate(UserRequest(body), "acme", "billing");

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe((int)HttpStatusCode.NotImplemented);
    }

    // The worker's [FromBody] binding failed these bodies with a 500 before the handler ran. The label is required,
    // so {} is not a shared certificate either.
    [Theory]
    [InlineData("", "The shared certificate is missing.")]
    [InlineData("null", "The shared certificate is missing.")]
    [InlineData("[1, 2]", "The request body is not a shared certificate (at $).")]
    [InlineData("{}", "The request body is not a shared certificate (at $).")]
    [InlineData("""{ "label": "bad label!" }""", "Invalid certificate label. Only letters, digits, hyphens, underscores, and dots are allowed.")]
    public async Task PostSharedCertificate_MissingOrInvalidBody_ReturnsBadRequestWithoutIssuing(string body, string message)
    {
        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService());

        var result = await http.PostSharedCertificate(UserRequest(body), "acme", "billing");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        backend.Calls.ShouldBeEmpty();
    }

    // The worker's [FromBody] binding refused a body without a content type; the handler reads it.
    [Fact]
    public async Task PostSharedCertificate_BodyWithoutAContentType_IssuesTheCertificate()
    {
        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService());
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent", LifetimeDays = 30 });

        var result = await http.PostSharedCertificate(UserRequest(body, contentType: false), "acme", "billing");

        var certificate = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SharedCertificate>();
        certificate.Label.ShouldBe("build-agent");
        certificate.Thumbprint.ShouldBe("THUMBPRINT");
        // The policy before the step-up, and again by the issue itself.
        backend.Calls.ShouldBe(["policy:acme.billing", "policy:acme.billing", "label:acme.billing:build-agent", "issue:acme.billing:build-agent:30", "store:acme.billing:THUMBPRINT"]);
    }

    // The access audit records who issued and who revoked a shared certificate, and the request it came with.
    [Fact]
    public async Task IssueAndRevokeSharedCertificate_PassTheAccessCallerToTheStore()
    {
        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService());
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent", LifetimeDays = 30 });

        (await http.PostSharedCertificate(UserRequest(body), "acme", "billing")).ShouldBeOfType<OkObjectResult>();
        (await http.DeleteSharedCertificate(TestRequests.User("DELETE"), "acme", "billing", "THUMBPRINT")).ShouldBeOfType<OkResult>();

        backend.Calls.ShouldContain("store:acme.billing:THUMBPRINT");
        backend.Calls.ShouldContain("revoke:acme.billing:THUMBPRINT");
        backend.Callers.Count.ShouldBe(2);
        backend.Callers[0].ShouldBeUserCaller();
        backend.Callers[1].ShouldBeUserCaller();
    }

    // A shared certificate is a credential, its private key and password: it needs a recent sign-in (Auth:StepUp), in
    // every build, before anything is issued (424-264).
    [Fact]
    public async Task PostSharedCertificate_WithAStaleSignIn_RequiresAStepUp()
    {
        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService());
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent" });

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.PostSharedCertificate(UserRequest(body).WithSignIn(TestRequests.StaleSignIn), "acme", "billing"));

        backend.Calls.ShouldNotContain(call => call.StartsWith("issue:", StringComparison.Ordinal));
    }

    // A shared certificate belongs to CertificateAndApiKey: a project without that kind gets a coded 400 and no
    // certificate, also with a stale sign-in: a new sign-in cannot change the policy, so it comes before the step-up.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostSharedCertificate_ProjectWithoutCertificateAndApiKey_IsBadRequestWithMachineAccessNotSupported(bool stale)
    {
        var backend = new SharedCertificateBackend { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] };
        var http = CreateHttp(backend.CreateService());
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent" });
        var request = stale ? UserRequest(body).WithSignIn(TestRequests.StaleSignIn) : UserRequest(body);

        var result = await http.PostSharedCertificate(request, "acme", "billing");

        var badRequest = result.ShouldBeOfType<ObjectResult>();
        badRequest.StatusCode.ShouldBe((int)HttpStatusCode.BadRequest);
        var error = badRequest.Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("The project acme.billing does not enable CertificateAndApiKey, which shared certificates belong to.");
        error.ErrorCode.ShouldBe(ErrorCodes.MachineAccessNotSupported);
        error.Error.ShouldBeNull();
        backend.Calls.ShouldBe(["policy:acme.billing"]);
    }

    // Shared certificates are managed by users (spec 7.4): a machine is refused in every build, also one whose
    // credentials carry every scope and User.Impersonation, before the body is read or a certificate is listed, issued or
    // revoked.
    [Fact]
    public async Task SharedCertificateRoutes_Machine_IsAccessDeniedInEveryBuild()
    {
        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService());
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent", LifetimeDays = 30 });

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.GetSharedCertificates(UserOnlyRoutes.Machine(), "acme", "billing"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.PostSharedCertificate(UserOnlyRoutes.Machine("POST", body), "acme", "billing"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.DeleteSharedCertificate(UserOnlyRoutes.Machine("DELETE"), "acme", "billing", "THUMBPRINT"));

        backend.Calls.ShouldBeEmpty();
    }

    // They need an Administrator; a user role check, so Debug builds (DEV_AUTH) skip it.
    [Fact]
    public async Task SharedCertificateRoutes_ByAContributor_AreAccessDenied()
    {
        if (DevAuth)
        {
            return;
        }

        var backend = new SharedCertificateBackend();
        var http = CreateHttp(backend.CreateService(), role: AccountRole.ContributorWithSecrets);
        var body = FunctionTestDoubles.ToJsonBody(new SharedCertificateCreate { Label = "build-agent", LifetimeDays = 30 });

        foreach (var call in new Func<Task>[]
                 {
                     () => http.GetSharedCertificates(TestRequests.User(), "acme", "billing"),
                     () => http.PostSharedCertificate(UserRequest(body), "acme", "billing"),
                     () => http.DeleteSharedCertificate(TestRequests.User("DELETE"), "acme", "billing", "THUMBPRINT"),
                 })
        {
            (await Should.ThrowAsync<AccessDeniedException>(call)).Message.ShouldBe("No Administrator access to 'acme.billing'.");
        }

        backend.Calls.ShouldBeEmpty();
    }

    // A machine renews its own certificate: the presented certificate identifies it, and it needs no scope.
    [Fact]
    public async Task PostRenewCertificate_TheMachineOfTheRoute_RenewsWithoutAScope()
    {
        var renewal = new RecordingRenewal();
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var request = TestRequests.Machine([], "POST", mtls: true);

        var result = await http.PostRenewCertificate(request, "acme", "billing", TestRequests.MachineId);

        result.ShouldBeOfType<OkObjectResult>();
        renewal.Calls.ShouldBe([$"acme.billing:{TestRequests.MachineId}:ABCD"]);

        // The machine itself renews, in the invocation of its request: the access audit records both.
        var caller = renewal.Callers.ShouldHaveSingleItem();
        caller.Actor.ShouldBe(AuditActor.Machine(TestRequests.MachineId));
        caller.CorrelationId.ShouldBe(request.FunctionContext.InvocationId);
    }

    // The certificate names its project (424-241): a route of another organization or project, also by case, is refused
    // with 401 before the renewal service, like a certificate of another machine.
    [Theory]
    [InlineData("globex", "billing")]
    [InlineData("acme", "web")]
    [InlineData("acme", "Billing")]
    public async Task PostRenewCertificate_RouteOfAnotherProjectThanTheCertificates_IsUnauthorized(string organization, string project)
    {
        var renewal = new RecordingRenewal();
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), organization, project, TestRequests.MachineId);

        result.ShouldBeOfType<UnauthorizedResult>();
        renewal.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task PostRenewCertificate_CredentialsWithoutAProject_AreUnauthorized()
    {
        var renewal = new RecordingRenewal();
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true, organization: null, project: null), "acme", "billing", TestRequests.MachineId);

        result.ShouldBeOfType<UnauthorizedResult>();
        renewal.Calls.ShouldBeEmpty();
    }

    // The body is the CertificateRenewalResult of the OpenAPI document, which the SDKs read (Pkcs12 in base64 and Password,
    // not the Certificate and CertificatePassword of a machine create), with its Outcome and without nulls.
    [Fact]
    public async Task PostRenewCertificate_Success_AnswersTheDocumentedResultWithTheCertificate()
    {
        var renewedAt = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
        var renewal = new RecordingRenewal(new CertificateRenewalResult
        {
            Outcome = CertificateRenewalOutcome.Success,
            Pkcs12 = [1, 2, 3],
            Password = "pa55",
            Thumbprint = "RENEWED",
            LastRenewalAt = renewedAt,
        });
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), "acme", "billing", TestRequests.MachineId);

        var body = Serialize(result.ShouldBeOfType<OkObjectResult>().Value);
        PropertyNames(body).ShouldBe(["Outcome", "Pkcs12", "Password", "Thumbprint", "LastRenewalAt"]);
        body.GetProperty("Outcome").GetString().ShouldBe("Success");
        body.GetProperty("Pkcs12").GetString().ShouldBe(Convert.ToBase64String([1, 2, 3]));
        body.GetProperty("Password").GetString().ShouldBe("pa55");
        body.GetProperty("Thumbprint").GetString().ShouldBe("RENEWED");
        body.GetProperty("LastRenewalAt").GetDateTimeOffset().ShouldBe(renewedAt);
    }

    [Fact]
    public async Task PostRenewCertificate_AlreadyRenewed_AnswersItsOutcomeAndMessageWithoutACertificate()
    {
        var renewedAt = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
        var renewal = new RecordingRenewal(new CertificateRenewalResult
        {
            Outcome = CertificateRenewalOutcome.AlreadyRenewed,
            Message = "The certificate for this machine access was already renewed.",
            LastRenewalAt = renewedAt,
        });
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), "acme", "billing", TestRequests.MachineId);

        var body = Serialize(result.ShouldBeOfType<OkObjectResult>().Value);
        PropertyNames(body).ShouldBe(["Outcome", "LastRenewalAt", "Message"]);
        body.GetProperty("Outcome").GetString().ShouldBe("AlreadyRenewed");
        body.GetProperty("Message").GetString().ShouldBe("The certificate for this machine access was already renewed.");
    }

    [Fact]
    public async Task PostRenewCertificate_BeforeTheWindow_IsABadRequestWithTheMessage()
    {
        var renewal = new RecordingRenewal(new CertificateRenewalResult
        {
            Outcome = CertificateRenewalOutcome.NotInRenewalWindow,
            Message = "Renewal is not yet permitted.",
        });
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), "acme", "billing", TestRequests.MachineId);

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("Renewal is not yet permitted.");
        error.ErrorCode.ShouldBe(ErrorCodes.NotInRenewalWindow);
    }

    // A certificate that is not the machine's current one, or a machine without its expiry.
    [Fact]
    public async Task PostRenewCertificate_NotTheCurrentCertificate_IsNotFoundWithTheMessageAndCode()
    {
        var renewal = new RecordingRenewal(new CertificateRenewalResult
        {
            Outcome = CertificateRenewalOutcome.NotFound,
            Message = "The presenting certificate does not match the current certificate for this machine access.",
        });
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), "acme", "billing", TestRequests.MachineId);

        var error = result.ShouldBeOfType<NotFoundObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("The presenting certificate does not match the current certificate for this machine access.");
        error.ErrorCode.ShouldBe(ErrorCodes.NotFound);
    }

    // A machine of a deleted project or organization (spec 2026-12-06, section 6) is refused as the handler's other
    // machine refusals: 401 without a body, never a 404 that would read as a deleted machine.
    [Fact]
    public async Task PostRenewCertificate_OfAMachineOfADeletedTarget_IsUnauthorizedWithoutABody()
    {
        var renewal = new RecordingRenewal(new CertificateRenewalResult
        {
            Outcome = CertificateRenewalOutcome.Refused,
            Message = $"Machine access '{TestRequests.MachineId}' was refused.",
        });
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        var result = await http.PostRenewCertificate(TestRequests.Machine([], "POST", mtls: true), "acme", "billing", TestRequests.MachineId);

        result.ShouldBeOfType<UnauthorizedResult>();
    }

    // The renewal stays machine-only by identity (spec 7.4): a user, another machine and a machine without its
    // certificate are 401, in every build.
    [Fact]
    public async Task PostRenewCertificate_ByAUserAnotherMachineOrWithoutTheCertificate_IsUnauthorized()
    {
        var renewal = new RecordingRenewal();
        var http = CreateHttp(sharedCertService: null, renewal: renewal);

        (await http.PostRenewCertificate(TestRequests.User("POST"), "acme", "billing", TestRequests.MachineId)).ShouldBeOfType<UnauthorizedResult>();
        (await http.PostRenewCertificate(TestRequests.Machine(method: "POST", machineId: "machine-2", mtls: true), "acme", "billing", TestRequests.MachineId)).ShouldBeOfType<UnauthorizedResult>();
        (await http.PostRenewCertificate(TestRequests.Machine(method: "POST"), "acme", "billing", TestRequests.MachineId)).ShouldBeOfType<UnauthorizedResult>();

        renewal.Calls.ShouldBeEmpty();
    }

    // The body as the API writes it, with its JSON options.
    private static JsonElement Serialize(object? value)
    {
        return JsonSerializer.SerializeToElement(value, FunctionTestDoubles.ApiJsonSerializerOptions);
    }

    private static List<string> PropertyNames(JsonElement body)
    {
        return body.EnumerateObject().Select(property => property.Name).ToList();
    }

    private static CertificatesHttp CreateHttp(
        SharedCertificateService? sharedCertService,
        AccountRole role = AccountRole.Administrator,
        ICertificateRenewalService? renewal = null)
    {
        return new CertificatesHttp(
            new RoleAccess(role),
            FunctionTestDoubles.ApiJsonOptions,
            NullLogger<CertificatesHttp>.Instance,
            renewalService: renewal,
            sharedCertService: sharedCertService);
    }

    // An administrator's request; the body goes as JSON, with its content type unless contentType is false.
    private static TestHttpRequestData UserRequest(string body, bool contentType = true)
    {
        var services = FunctionTestDoubles.RequestServices;
        var headers = contentType ? FunctionTestDoubles.JsonContentType() : null;
        var (context, request) = FunctionTestDoubles.CreateRequest(services, headers, "POST", body);
        context.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim>
        {
            new("sub", "user-1"),
            new("scp", Scopes.User.Impersonation),
        };
        context.Items[FunctionContextItemKeys.SignInRecency] = TestRequests.RecentSignIn;
        return request;
    }

    // The policy store, the certificate store and the authority of SharedCertificateService in one: a project that
    // enables CertificateAndApiKey (unless the test enables other kinds), no label taken yet, and a certificate for
    // every request.
    private sealed class SharedCertificateBackend : IMachineAuthenticationPolicyStore, ISharedCertificateStore, IClientCertificateAuthority
    {
        public List<string> Calls { get; } = [];

        // The caller of every store and revoke, in order.
        public List<AccessCaller> Callers { get; } = [];

        public IReadOnlyList<MachineCredentialKind> EnabledCredentialKinds { get; init; } = [MachineCredentialKind.CertificateAndApiKey];

        public SharedCertificateService CreateService()
        {
            return new SharedCertificateService(
                this,
                this,
                this,
                new AppSettingsAvailability(),
                UnlimitedOrganizationPlans.Instance,
                NullLogger<SharedCertificateService>.Instance);
        }

        public Task<MachineAuthenticationPolicy?> GetAsync(string organization, string project)
        {
            Calls.Add($"policy:{organization}.{project}");
            return Task.FromResult<MachineAuthenticationPolicy?>(new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = EnabledCredentialKinds,
            });
        }

        public Task<bool> LabelExistsAsync(string organization, string project, string label)
        {
            Calls.Add($"label:{organization}.{project}:{label}");
            return Task.FromResult(false);
        }

        public Task<IssuedCertificate> IssueSharedCertificateAsync(string organization, string project, string label, int lifetimeDays)
        {
            Calls.Add($"issue:{organization}.{project}:{label}:{lifetimeDays}");
            var notBefore = DateTimeOffset.UnixEpoch;
            return Task.FromResult(new IssuedCertificate([1, 2, 3], "secret", "THUMBPRINT", "01", notBefore, notBefore.AddDays(lifetimeDays)));
        }

        public Task StoreAsync(string organization, string project, SharedCertificate certificate, AccessCaller caller)
        {
            Calls.Add($"store:{organization}.{project}:{certificate.Thumbprint}");
            Callers.Add(caller);
            return Task.CompletedTask;
        }

        // Every certificate exists and is revoked.
        public Task<bool> RevokeAsync(string organization, string project, string thumbprint, AccessCaller caller)
        {
            Calls.Add($"revoke:{organization}.{project}:{thumbprint}");
            Callers.Add(caller);
            return Task.FromResult(true);
        }

        public Task SetAsync(string organization, string project, MachineAuthenticationPolicy policy, AccessCaller caller, MachineAuthenticationPrecondition? expected = null) => throw new NotSupportedException();

        public Task<IReadOnlyList<SharedCertificate>> ListAsync(string organization, string project) => throw new NotSupportedException();

        public Task<SharedCertificate?> GetByThumbprintAsync(string organization, string project, string thumbprint) => throw new NotSupportedException();

        public Task<IssuedCertificate> IssueCertificateAsync(string organization, string project, string machineAccessId, int lifetimeDays)
            => throw new NotSupportedException();
    }

    private sealed class RecordingRenewal : ICertificateRenewalService
    {
        private readonly CertificateRenewalResult _result;

        public RecordingRenewal(CertificateRenewalResult? result = null)
        {
            _result = result ?? new CertificateRenewalResult { Outcome = CertificateRenewalOutcome.Success, Thumbprint = "RENEWED" };
        }

        public List<string> Calls { get; } = [];

        public List<AccessCaller> Callers { get; } = [];

        public Task<CertificateRenewalResult> RenewAsync(string organization, string project, string machineAccessId, string presentingThumbprint, AccessCaller caller)
        {
            Callers.Add(caller);
            Calls.Add($"{organization}.{project}:{machineAccessId}:{presentingThumbprint}");
            return Task.FromResult(_result);
        }
    }
}
