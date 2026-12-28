using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Features;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// A machine presents what its own kind requires, and its project has to enable that kind.
public class MachineAuthenticationMiddlewareTests
{
    private const string CertificateHeader = "X-ARR-ClientCert";
    private const string MachineId = "3f2c6a8e-6c1d-4a59-9a47-0a2f4f4c1b2d";

    private static readonly string CertificateValue = CreateCertificateValue();

    // The scopes of a reader machine, as its credential records store them.
    private static readonly IReadOnlyList<MachineScope> ReaderScopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    private readonly RecordingMiddleware _middleware = new();
    private readonly FakePolicyStore _policyStore = new();
    private readonly FixedPlans _plans = new();
    private readonly DeletedTargets _deletions = new();
    private readonly FakeApiKeyValidator _apiKeyValidator = new();
    private readonly FakeCertificateValidator _certificateValidator = new();
    private MachineCredentialKind[] _turnedOff = [];

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true, false)]
    [InlineData(MachineCredentialKind.Certificate, false, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, true)]
    public async Task MachineOfAnEnabledKind_WithItsCredentials_IsAuthenticated(MachineCredentialKind kind, bool sendApiKey, bool sendCertificate)
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(kind);

        var (called, context) = await InvokeAsync(sendApiKey, sendCertificate);

        called.ShouldBeTrue();
        _middleware.Response.ShouldBeNull();
        context.Items[FunctionContextItemKeys.MachineIdentity].ShouldBe(MachineId);

        // The project the credentials were issued for, which the access checks match to the route (424-241).
        context.Items[FunctionContextItemKeys.MachineOrganization].ShouldBe("org1");
        context.Items[FunctionContextItemKeys.MachineProject].ShouldBe("proj1");
        context.Items.ContainsKey(FunctionContextItemKeys.MachineCredentialKind).ShouldBeFalse();
    }

    [Fact]
    public async Task MachinesOfDifferentKinds_WorkSideBySideInOneProject()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate);

        GiveMachine(MachineCredentialKind.ApiKey);
        (await InvokeAsync(sendApiKey: true, sendCertificate: false)).Called.ShouldBeTrue();

        GiveMachine(MachineCredentialKind.Certificate);
        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeTrue();
    }

    [Fact]
    public async Task MachineOfAKindTheProjectNoLongerEnables_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.ApiKey);

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: false);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CertificateAndApiKeyMachine_WithOnlyItsApiKey_IsUnauthorized()
    {
        // ApiKey is enabled too, but this machine was created to send both.
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(MachineCredentialKind.CertificateAndApiKey);

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: false);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApiKeyOfAClientCredentialsProject_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ClientCredentials);
        GiveMachine(MachineCredentialKind.ApiKey);

        (await InvokeAsync(sendApiKey: true, sendCertificate: false)).Called.ShouldBeFalse();
    }

    // The deployment turned off the only kind of the project: its old API keys don't come back (424-480).
    [Fact]
    public async Task ApiKeyOfAProjectWhoseKindsAreTurnedOff_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        _turnedOff = [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey];
        GiveMachine(MachineCredentialKind.ApiKey);

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: false);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // The platform turns a kind off while the API runs: the next request of its machines is refused, and they work again
    // once the kind is back, since nothing about them was changed (424-458).
    [Fact]
    public async Task MachineOfAKindThatIsTurnedOffMeanwhile_IsUnauthorized_UntilItIsBack()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.Certificate);
        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeTrue();

        _turnedOff = [MachineCredentialKind.Certificate];
        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        _turnedOff = [];
        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeTrue();
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, false)]
    public async Task UnknownMachineKind_UsesTheKindOfThePresentedCredentials(MachineCredentialKind enabled, bool accepted)
    {
        _policyStore.Policy = Enable(enabled);
        _apiKeyValidator.Result = new ApiKeyValidationResult("org1", "proj1", MachineId, ReaderScopes);

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: false);

        called.ShouldBe(accepted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MachineCertificateWithoutAKind_IsUnauthorized(bool sendApiKey)
    {
        // Certificate is enabled, but the presented credentials don't tell the machine's own kind.
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(MachineCredentialKind.CertificateAndApiKey);
        _certificateValidator.Result = _certificateValidator.Result! with { CredentialKind = null };

        var (called, _) = await InvokeAsync(sendApiKey, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithoutAProjectPolicy_TheDeploymentDefaultKindIsEnabled()
    {
        GiveMachine(MachineCredentialKind.Certificate);

        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeFalse();

        GiveMachine(MachineCredentialKind.ApiKey);

        (await InvokeAsync(sendApiKey: true, sendCertificate: false)).Called.ShouldBeTrue();
    }

    [Fact]
    public async Task SharedCertificate_WithTheKeyOfACertificateAndApiKeyMachine_IsAuthenticated()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeTrue();
        context.Items[FunctionContextItemKeys.MachineIdentity].ShouldBe(MachineId);
        context.Items[FunctionContextItemKeys.PresentingCertificateThumbprint].ShouldBe("SHARED");
        context.Items[FunctionContextItemKeys.MachineOrganization].ShouldBe("org1");
        context.Items[FunctionContextItemKeys.MachineProject].ShouldBe("proj1");
    }

    // The two halves of a login are of one project, exactly: names that differ only by case are two projects, so a shared
    // certificate of one is no certificate half for a machine of the other (it would also open the mTLS secrets).
    [Theory]
    [InlineData("Org1", "proj1")]
    [InlineData("org1", "Proj1")]
    public async Task SharedCertificate_OfAProjectThatDiffersByCase_IsUnauthorized(string organization, string project)
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);
        _certificateValidator.Result = _certificateValidator.Result! with { Organization = organization, Project = project };

        await ShouldBeUnauthorizedAsync();
    }

    [Theory]
    [InlineData("Org1", "proj1", MachineId)]
    [InlineData("org1", "Proj1", MachineId)]
    [InlineData("org1", "proj1", "3F2C6A8E-6C1D-4A59-9A47-0A2F4F4C1B2D")]
    public async Task MachineCertificate_ThatDiffersFromTheKeyByCase_IsUnauthorized(string organization, string project, string machineId)
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(MachineCredentialKind.CertificateAndApiKey);
        _certificateValidator.Result = _certificateValidator.Result! with { Organization = organization, Project = project, MachineAccessId = machineId };

        await ShouldBeUnauthorizedAsync();
    }

    // The certificate names the project: the SAN's organization and project, as the validator read them.
    [Fact]
    public async Task Certificate_NamesTheProjectOfItsSan()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.Certificate);
        _certificateValidator.Result = _certificateValidator.Result! with { Organization = "acme", Project = "billing" };

        var (called, context) = await InvokeAsync(sendApiKey: false, sendCertificate: true);

        called.ShouldBeTrue();
        context.Items[FunctionContextItemKeys.MachineOrganization].ShouldBe("acme");
        context.Items[FunctionContextItemKeys.MachineProject].ShouldBe("billing");
    }

    [Fact]
    public async Task SharedCertificate_WithTheKeyOfAnApiKeyMachine_IsUnauthorized()
    {
        // ApiKey is enabled, but a shared certificate belongs to CertificateAndApiKey: it must not ride along.
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.ApiKey);

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        context.Items.ContainsKey(FunctionContextItemKeys.PresentingCertificateThumbprint).ShouldBeFalse();
        context.Items.ContainsKey(FunctionContextItemKeys.MachineOrganization).ShouldBeFalse();
        context.Items.ContainsKey(FunctionContextItemKeys.MachineProject).ShouldBeFalse();
    }

    [Fact]
    public async Task SharedCertificate_OfAProjectThatNoLongerEnablesCertificateAndApiKey_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);

        (await InvokeAsync(sendApiKey: true, sendCertificate: true)).Called.ShouldBeFalse();
    }

    [Fact]
    public async Task SharedCertificate_WithoutAnApiKey_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);

        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeFalse();
    }

    [Fact]
    public async Task SharedCertificate_WithTheKeyOfAMachineOfUnknownKind_IsUnauthorized()
    {
        // The machine may be an ApiKey one: the shared certificate must not make it pass as CertificateAndApiKey.
        _apiKeyValidator.Result = new ApiKeyValidationResult("org1", "proj1", MachineId, ReaderScopes);
        _certificateValidator.Result = SharedCertificateResult();
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey);

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        context.Items.ContainsKey(FunctionContextItemKeys.PresentingCertificateThumbprint).ShouldBeFalse();
    }

    // The roles claims carry the scopes of one record: the certificate record for a machine certificate, the API key
    // otherwise.
    [Fact]
    public async Task RoleClaims_OfAnApiKey_HoldItsScopes()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey);
        GiveMachine(MachineCredentialKind.ApiKey);
        _apiKeyValidator.Result = _apiKeyValidator.Result! with { Scopes = [.. ReaderScopes, MachineScope.ConfigurationTransfer] };

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: false);

        called.ShouldBeTrue();
        Roles(context).ShouldBe([Scopes.Annotation.Read, Scopes.Configuration.Read, Scopes.Configuration.Transfer]);
    }

    [Fact]
    public async Task RoleClaims_OfAMachineCertificateWithItsApiKey_HoldTheScopesOfTheCertificate()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(MachineCredentialKind.CertificateAndApiKey);
        _certificateValidator.Result = _certificateValidator.Result! with { Scopes = [.. ReaderScopes, MachineScope.SchemaWrite] };
        _apiKeyValidator.Result = _apiKeyValidator.Result! with { Scopes = [.. ReaderScopes, MachineScope.KeyValueManage] };

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeTrue();
        Roles(context).ShouldBe([Scopes.Annotation.Read, Scopes.Configuration.Read, Scopes.Schema.Write]);
    }

    [Fact]
    public async Task RoleClaims_OfAMachineCertificate_HoldItsScopes()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.Certificate);
        _certificateValidator.Result = _certificateValidator.Result! with { Scopes = [.. ReaderScopes, MachineScope.TemplateWrite] };

        var (called, context) = await InvokeAsync(sendApiKey: false, sendCertificate: true);

        called.ShouldBeTrue();
        Roles(context).ShouldBe([Scopes.Annotation.Read, Scopes.Configuration.Read, Scopes.Template.Write]);
    }

    [Fact]
    public async Task RoleClaims_OfASharedCertificateWithAnApiKey_HoldTheScopesOfTheApiKey()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);
        _apiKeyValidator.Result = _apiKeyValidator.Result! with { Scopes = [.. ReaderScopes, MachineScope.AnnotationManage] };

        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeTrue();
        Roles(context).ShouldBe([Scopes.Annotation.Read, Scopes.Configuration.Read, Scopes.Annotation.Manage]);
    }

    // One roles claim per stored scope, nothing more.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RoleClaims_AreTheStoredScopesOnly(bool sendApiKey, bool sendCertificate)
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate);
        GiveMachine(sendApiKey ? MachineCredentialKind.ApiKey : MachineCredentialKind.Certificate);

        var (called, context) = await InvokeAsync(sendApiKey, sendCertificate);

        called.ShouldBeTrue();
        Roles(context).ShouldBe([Scopes.Annotation.Read, Scopes.Configuration.Read]);
    }

    // The scope strings of the stored list, in its order, which is the enum order of MachineScopes.Normalize.
    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true, false)]
    [InlineData(MachineCredentialKind.Certificate, false, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, true)]
    public async Task RoleClaims_OfEveryScope_AreTheScopeStringsInEnumOrder(MachineCredentialKind kind, bool sendApiKey, bool sendCertificate)
    {
        _policyStore.Policy = Enable(kind);
        GiveMachine(kind, MachineScopes.All);

        var (called, context) = await InvokeAsync(sendApiKey, sendCertificate);

        called.ShouldBeTrue();
        Roles(context).ShouldBe(
        [
            Scopes.Annotation.Read,
            Scopes.Annotation.Write,
            Scopes.Configuration.Read,
            Scopes.Configuration.Write,
            Scopes.Secrets.Read,
            Scopes.Secrets.Write,
            Scopes.Configuration.Transfer,
            Scopes.Schema.Write,
            Scopes.Template.Write,
            Scopes.Annotation.Manage,
            Scopes.KeyValue.Manage,
        ]);
    }

    // A credential record without scopes, such as one written before the scopes were stored, authenticates nobody.
    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true, false)]
    [InlineData(MachineCredentialKind.Certificate, false, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, true)]
    public async Task CredentialWithoutScopes_IsUnauthorized(MachineCredentialKind kind, bool sendApiKey, bool sendCertificate)
    {
        _policyStore.Policy = Enable(kind);
        GiveMachine(kind, []);

        var (called, context) = await InvokeAsync(sendApiKey, sendCertificate);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        context.Items.ContainsKey(FunctionContextItemKeys.CachedClaims).ShouldBeFalse();
        context.Items.ContainsKey(FunctionContextItemKeys.MachineIdentity).ShouldBeFalse();
    }

    // The certificate record decides for a machine certificate, so the scopes of its API key do not stand in for it.
    [Fact]
    public async Task MachineCertificateWithoutScopes_IsUnauthorizedAlsoWhenItsApiKeyHasSome()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachine(MachineCredentialKind.CertificateAndApiKey);
        _certificateValidator.Result = _certificateValidator.Result! with { Scopes = [] };

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // A shared certificate has no scopes; the API key brings them, or nothing does.
    [Fact]
    public async Task SharedCertificate_WithAnApiKeyWithoutScopes_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.CertificateAndApiKey);
        GiveMachineWithSharedCertificate(MachineCredentialKind.CertificateAndApiKey);
        _apiKeyValidator.Result = _apiKeyValidator.Result! with { Scopes = [] };

        var (called, _) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // The plan lost the certificates: the machines go on until their last day, and then are told so by a 403.
    [Theory]
    [InlineData(MachineCredentialKind.Certificate, false)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true)]
    public async Task ACertificateOutsideThePlan_WorksUntilItsLastDay(MachineCredentialKind kind, bool sendApiKey)
    {
        _policyStore.Policy = Enable(kind);
        GiveMachine(kind);

        _plans.Without(PlatformFeatures.Certificates, FixedPlans.Now.AddTicks(1));
        (await InvokeAsync(sendApiKey, sendCertificate: true)).Called.ShouldBeTrue();

        _plans.Without(PlatformFeatures.Certificates, FixedPlans.Now);
        var exception = await Should.ThrowAsync<AccessDeniedException>(() => InvokeAsync(sendApiKey, sendCertificate: true));

        exception.ErrorCode.ShouldBe(ErrorCodes.FeatureNotInPlan);
        exception.Message.ShouldContain("its existing machines worked until 2027-03-01 12:00 UTC.");
        _plans.AskedForNew.ShouldBeEmpty("a sign-in never waits for the plan to be read again");
    }

    // A deletion revokes the machines (424-390): the answer names no plan then, also when the plan would refuse them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACertificateOutsideThePlan_OfADeletedTarget_IsUnauthorized(bool isOrganizationDeleted)
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.Certificate);
        _plans.Without(PlatformFeatures.Certificates, FixedPlans.Now);
        _ = isOrganizationDeleted ? _deletions.Organization("org1") : _deletions.Project("org1", "proj1");

        var (called, _) = await InvokeAsync(sendApiKey: false, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _deletions.Reads.ShouldBe([new DeletionRead("org1", "proj1", true)]);
    }

    // Nobody knows when it ended, so nobody is locked out.
    [Fact]
    public async Task ACertificateOutsideThePlan_WithoutALastDay_Works()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.Certificate);
        GiveMachine(MachineCredentialKind.Certificate);
        _plans.Without(PlatformFeatures.Certificates);

        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeTrue();
    }

    [Fact]
    public async Task AnApiKey_WorksInEveryPlan()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey);
        GiveMachine(MachineCredentialKind.ApiKey);

        foreach (var feature in PlatformFeatures.DecidedByPlan)
        {
            _plans.Without(feature, FixedPlans.Now.AddDays(-1));
        }

        (await InvokeAsync(sendApiKey: true, sendCertificate: false)).Called.ShouldBeTrue();
    }

    // A machine that can't sign in anyway stays a plain 401, which tells nothing about the organization.
    [Fact]
    public async Task ACertificateOutsideThePlan_OfAProjectThatDoesNotEnableIt_IsUnauthorized()
    {
        _policyStore.Policy = Enable(MachineCredentialKind.ApiKey);
        GiveMachine(MachineCredentialKind.Certificate);
        _plans.Without(PlatformFeatures.Certificates, FixedPlans.Now);

        (await InvokeAsync(sendApiKey: false, sendCertificate: true)).Called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static List<string> Roles(TestFunctionContext context)
    {
        return ((IEnumerable<Claim>)context.Items[FunctionContextItemKeys.CachedClaims])
            .Where(claim => claim.Type == "roles")
            .Select(claim => claim.Value)
            .ToList();
    }

    private static ClientCertificateValidationResult SharedCertificateResult()
    {
        return new ClientCertificateValidationResult(
            "org1",
            "proj1",
            null,
            [],
            "SHARED",
            ClientCertificateKind.Shared,
            null);
    }

    private static MachineAuthenticationPolicy Enable(params MachineCredentialKind[] kinds)
    {
        return new MachineAuthenticationPolicy { EnabledCredentialKinds = kinds };
    }

    private static string CreateCertificateValue()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=machine", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Cert));
    }

    // Both credentials are sent, the request is refused, and no identity is left behind.
    private async Task ShouldBeUnauthorizedAsync()
    {
        var (called, context) = await InvokeAsync(sendApiKey: true, sendCertificate: true);

        called.ShouldBeFalse();
        _middleware.Response!.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        context.Items.ShouldBeEmpty();
    }

    // Both credential records of the machine, with the reader scopes unless others are given.
    private void GiveMachine(MachineCredentialKind kind, IReadOnlyList<MachineScope>? scopes = null)
    {
        _apiKeyValidator.Result = new ApiKeyValidationResult("org1", "proj1", MachineId, scopes ?? ReaderScopes, kind);
        _certificateValidator.Result = new ClientCertificateValidationResult(
            "org1",
            "proj1",
            MachineId,
            scopes ?? ReaderScopes,
            "THUMBPRINT",
            ClientCertificateKind.Machine,
            null,
            kind);
    }

    private void GiveMachineWithSharedCertificate(MachineCredentialKind kind)
    {
        _apiKeyValidator.Result = new ApiKeyValidationResult("org1", "proj1", MachineId, ReaderScopes, kind);
        _certificateValidator.Result = SharedCertificateResult();
    }

    private async Task<(bool Called, TestFunctionContext Context)> InvokeAsync(bool sendApiKey, bool sendCertificate)
    {
        var headers = new Dictionary<string, string>();

        if (sendApiKey)
        {
            headers["Authorization"] = $"ApiKey 2s.org1.proj1.{MachineId}.secret";
        }

        if (sendCertificate)
        {
            headers[CertificateHeader] = CertificateValue;
        }

        var services = new ServiceCollection()
            .AddSingleton<IDeploymentAvailability>(new AppSettingsAvailability(new MachineAuthenticationOptions
            {
                CertificateHeaderName = CertificateHeader,
                IsCertificateHeaderFromClientAllowed = true,
                DisabledCredentialKinds = _turnedOff,
            }))
            .AddSingleton<IOrganizationPlans>(_plans)
            .AddSingleton<IDeletionStateReader>(_deletions)
            .AddSingleton<IMachineAuthenticationPolicyStore>(_policyStore)
            .AddSingleton<IApiKeyValidator>(_apiKeyValidator)
            .AddSingleton<IClientCertificateValidator>(_certificateValidator)
            .BuildServiceProvider();
        var (context, _) = FunctionTestDoubles.CreateRequest(services, headers);
        var called = false;

        await _middleware.Invoke(context, _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        return (called, context);
    }

    private sealed class RecordingMiddleware : MachineAuthenticationMiddleware
    {
        public RecordingMiddleware()
            : base(NullLogger<MachineAuthenticationMiddleware>.Instance)
        {
        }

        public HttpResponseData? Response { get; private set; }

        protected override void AssignResponse(FunctionContext context, HttpResponseData response)
        {
            Response = response;
        }
    }

    private sealed class FakePolicyStore : IMachineAuthenticationPolicyStore
    {
        public MachineAuthenticationPolicy? Policy { get; set; }

        public Task<MachineAuthenticationPolicy?> GetAsync(string organization, string project)
        {
            return Task.FromResult(Policy);
        }

        public Task SetAsync(string organization, string project, MachineAuthenticationPolicy policy, AccessCaller caller, MachineAuthenticationPrecondition? expected = null)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class FakeApiKeyValidator : IApiKeyValidator
    {
        public ApiKeyValidationResult? Result { get; set; }

        public Task<ApiKeyValidationResult?> ValidateAsync(string rawApiKey)
        {
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeCertificateValidator : IClientCertificateValidator
    {
        public ClientCertificateValidationResult? Result { get; set; }

        public Task<ClientCertificateValidationResult?> ValidateAsync(X509Certificate2 clientCertificate)
        {
            return Task.FromResult(Result);
        }
    }
}
