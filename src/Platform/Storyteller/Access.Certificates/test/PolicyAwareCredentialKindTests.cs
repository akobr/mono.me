using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace _42.Platform.Storyteller.Access.Certificates.UnitTests;

// A machine picks one of the kinds its project enables; a certificate gets the project's default lifetime.
public class PolicyAwareCredentialKindTests
{
    private static readonly DateTimeOffset NotAfter = new(2027, 1, 12, 0, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMachineAuthenticationPolicyStore> _policyStore = new();
    private readonly Mock<IApiKeyHashStore> _hashStore = new();
    private readonly Mock<IClientCertificateAuthority> _authority = new();
    private readonly List<int> _lifetimes = [];

    public PolicyAwareCredentialKindTests()
    {
        _authority
            .Setup(authority => authority.IssueCertificateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .Callback((string _, string _, string _, int days) => _lifetimes.Add(days))
            .ReturnsAsync(new IssuedCertificate([1, 2, 3], "password", "THUMBPRINT", "01", NotAfter.AddDays(-90), NotAfter));
        SetPolicy(new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
            CredentialKind = MachineCredentialKind.Certificate,
            CertificateLifetimeDays = 90,
        });
    }

    [Fact]
    public async Task Create_WithoutAKind_UsesTheProjectDefaultKindAndLifetime()
    {
        var access = await CreateService().CreateMachineAccessAsync(Model());

        access.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
        access.CertificateLifetimeDays.ShouldBe(90);
        access.CertificateNotAfter.ShouldBe(NotAfter);
        _lifetimes.ShouldBe([90]);
    }

    // The access service writes the machine document from what the router returns, and nothing else keeps the certificate.
    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Create_WithACertificate_ReturnsWhatTheMachineDocumentKeepsOfIt(MachineCredentialKind kind)
    {
        var access = await CreateService().CreateMachineAccessAsync(Model(kind));

        access.CertificateThumbprint.ShouldBe("THUMBPRINT");
        access.CertificateSerialNumber.ShouldBe("01");
        access.CertificateNotBefore.ShouldBe(NotAfter.AddDays(-90));
        access.CertificateNotAfter.ShouldBe(NotAfter);
        access.Certificate.ShouldBe(Convert.ToBase64String([1, 2, 3]));
        access.CertificatePassword.ShouldBe("password");
    }

    // Both serializers of the API: the serial number and the start of the validity are only on their way to the document.
    [Fact]
    public async Task TheAnswerOfACreate_HasNeitherTheSerialNumberNorTheStartOfTheValidity()
    {
        var access = await CreateService().CreateMachineAccessAsync(Model());

        foreach (var json in new[] { System.Text.Json.JsonSerializer.Serialize(access), Newtonsoft.Json.JsonConvert.SerializeObject(access) })
        {
            json.ShouldContain(nameof(MachineAccess.CertificateThumbprint));
            json.ShouldNotContain(nameof(MachineAccess.CertificateSerialNumber));
            json.ShouldNotContain(nameof(MachineAccess.CertificateNotBefore));
        }
    }

    // In the first seconds of an instance the platform may say only now that the default kind of the project is off.
    [Fact]
    public async Task Create_WithoutAKind_WhenTheDefaultIsTurnedOffNow_UsesTheNextOne()
    {
        var access = await CreateService(availability: new ArrivingAvailability(MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey)).CreateMachineAccessAsync(Model());

        access.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_AnEnabledKind_IsUsedInsteadOfTheDefault()
    {
        var access = await CreateService().CreateMachineAccessAsync(Model(MachineCredentialKind.ApiKey));

        access.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        access.AccessKey.ShouldStartWith("2s.");
        access.CertificateLifetimeDays.ShouldBeNull();
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_CertificateAndApiKey_HasTheCombinedKind()
    {
        var access = await CreateService().CreateMachineAccessAsync(Model(MachineCredentialKind.CertificateAndApiKey));

        access.CredentialKind.ShouldBe(MachineCredentialKind.CertificateAndApiKey);
        access.CertificateLifetimeDays.ShouldBe(90);
    }

    [Fact]
    public async Task Create_ARequestedLifetime_WinsOverTheProjectDefault()
    {
        var access = await CreateService().CreateMachineAccessAsync(Model(MachineCredentialKind.Certificate, lifetimeDays: 30));

        access.CertificateLifetimeDays.ShouldBe(30);
        _lifetimes.ShouldBe([30]);
    }

    [Fact]
    public async Task Create_ALifetimeOutOfBounds_IsClamped()
    {
        await CreateService().CreateMachineAccessAsync(Model(MachineCredentialKind.Certificate, lifetimeDays: 99_999));

        _lifetimes.ShouldBe([3650]);
    }

    [Fact]
    public async Task Create_AKindTheProjectDoesNotEnable_IsNotSupported()
    {
        var exception = await Should.ThrowAsync<MachineAccessNotSupportedException>(
            () => CreateService().CreateMachineAccessAsync(Model(MachineCredentialKind.ClientCredentials)));

        exception.Message.ShouldBe("The credential kind ClientCredentials is not enabled in the project org1.proj1.");
        _hashStore.VerifyNoOtherCalls();
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_WithoutAProjectPolicy_EnablesOnlyTheDeploymentDefault()
    {
        SetPolicy(null);
        var service = CreateService();

        (await service.CreateMachineAccessAsync(Model())).CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        await Should.ThrowAsync<MachineAccessNotSupportedException>(() => service.CreateMachineAccessAsync(Model(MachineCredentialKind.Certificate)));
    }

    [Fact]
    public async Task Create_LegacyCertificatePolicy_UsesItsLifetime()
    {
        SetPolicy(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate, CertificateLifetimeDays = 45 });

        var access = await CreateService().CreateMachineAccessAsync(Model());

        access.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
        _lifetimes.ShouldBe([45]);
    }

    [Fact]
    public async Task Create_CertificateAndApiKeyWithASharedCertificate_IssuesNoCertificate()
    {
        var access = await CreateService().CreateMachineAccessAsync(
            Model(MachineCredentialKind.CertificateAndApiKey, lifetimeDays: 30, useSharedCertificate: true));

        access.CredentialKind.ShouldBe(MachineCredentialKind.CertificateAndApiKey);
        access.UsesSharedCertificate.ShouldBeTrue();
        access.AccessKey.ShouldStartWith("2s.");
        access.Certificate.ShouldBeNull();
        access.CertificatePassword.ShouldBeNull();
        access.CertificateThumbprint.ShouldBeNull();
        access.CertificateLifetimeDays.ShouldBeNull();
        access.CertificateNotAfter.ShouldBeNull();
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_ASharedCertificateWithTheDefaultCertificateAndApiKeyKind_IssuesNoCertificate()
    {
        SetPolicy(new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.CertificateAndApiKey],
            CredentialKind = MachineCredentialKind.CertificateAndApiKey,
        });

        var access = await CreateService().CreateMachineAccessAsync(Model(useSharedCertificate: true));

        access.CredentialKind.ShouldBe(MachineCredentialKind.CertificateAndApiKey);
        access.UsesSharedCertificate.ShouldBeTrue();
        _authority.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(null)]
    public async Task Create_ASharedCertificateWithAnotherKind_IsNotSupported(MachineCredentialKind? kind)
    {
        // the project default is Certificate
        var exception = await Should.ThrowAsync<MachineAccessNotSupportedException>(
            () => CreateService().CreateMachineAccessAsync(Model(kind, useSharedCertificate: true)));

        exception.Message.ShouldStartWith("Only CertificateAndApiKey machines can use a shared certificate");
        _hashStore.VerifyNoOtherCalls();
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_CertificateAndApiKeyWithoutASharedCertificate_IssuesItsOwn()
    {
        var access = await CreateService().CreateMachineAccessAsync(
            Model(MachineCredentialKind.CertificateAndApiKey, useSharedCertificate: false));

        access.UsesSharedCertificate.ShouldBeFalse();
        access.CertificateThumbprint.ShouldBe("THUMBPRINT");
        _lifetimes.ShouldBe([90]);
    }

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Create_AKindTheDeploymentTurnsOff_IsNotOffered(MachineCredentialKind kind)
    {
        var service = CreateService([MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey]);

        var exception = await Should.ThrowAsync<ConflictException>(
            () => service.CreateMachineAccessAsync(Model(kind)));

        exception.ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        exception.Message.ShouldBe(FeatureErrors.NotOffered(kind).Message);
        _authority.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_WithoutAKind_WhenTheDefaultIsTurnedOff_UsesTheNextEnabledKind()
    {
        var access = await CreateService([MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey])
            .CreateMachineAccessAsync(Model());

        access.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        _authority.VerifyNoOtherCalls();
    }

    // No fallback to API keys: the project never enabled them (424-480).
    [Fact]
    public async Task Create_WhenEveryEnabledKindIsTurnedOff_IsNotSupported()
    {
        SetPolicy(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.Certificate], CredentialKind = MachineCredentialKind.Certificate });
        var service = CreateService([MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey]);

        var withoutKind = await Should.ThrowAsync<MachineAccessNotSupportedException>(() => service.CreateMachineAccessAsync(Model()));
        var apiKey = await Should.ThrowAsync<MachineAccessNotSupportedException>(() => service.CreateMachineAccessAsync(Model(MachineCredentialKind.ApiKey)));

        withoutKind.Message.ShouldBe("The project org1.proj1 enables no machine credential kind that this deployment offers.");
        apiKey.Message.ShouldBe("The credential kind ApiKey is not enabled in the project org1.proj1.");
        _authority.VerifyNoOtherCalls();
        _hashStore.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Create_AKindOutsideThePlan_IsNotInPlan(MachineCredentialKind kind)
    {
        var service = CreateService(plans: Without(PlatformFeatures.Certificates));

        var exception = await Should.ThrowAsync<ConflictException>(() => service.CreateMachineAccessAsync(Model(kind)));

        exception.ErrorCode.ShouldBe(ErrorCodes.FeatureNotInPlan);
        exception.Message.ShouldBe($"The plan of the organization 'org1' doesn't include {FeatureErrors.Describe(kind)} (Certificates).");
        _authority.VerifyNoOtherCalls();
        _hashStore.VerifyNoOtherCalls();
    }

    // The deployment first, then the plan, then the project: the reason that is the hardest to change is told.
    [Fact]
    public async Task Create_WithMoreReasonsAgainstIt_TellsTheDeploymentThenThePlanThenTheProject()
    {
        SetPolicy(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey], CredentialKind = MachineCredentialKind.ApiKey });
        var model = Model(MachineCredentialKind.Certificate);

        var byDeployment = await Should.ThrowAsync<ConflictException>(
            () => CreateService([MachineCredentialKind.Certificate], Without(PlatformFeatures.Certificates)).CreateMachineAccessAsync(model));
        var byPlan = await Should.ThrowAsync<ConflictException>(
            () => CreateService(plans: Without(PlatformFeatures.Certificates)).CreateMachineAccessAsync(model));
        await Should.ThrowAsync<MachineAccessNotSupportedException>(() => CreateService().CreateMachineAccessAsync(model));

        (byDeployment.ErrorCode, byPlan.ErrorCode).ShouldBe((ErrorCodes.FeatureNotOffered, ErrorCodes.FeatureNotInPlan));
    }

    // An API key is what an organization can always go back to.
    [Fact]
    public async Task Create_AnApiKey_WorksWithNothingInThePlan()
    {
        SetPolicy(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey], CredentialKind = MachineCredentialKind.ApiKey });

        var access = await CreateService(plans: Without([.. PlatformFeatures.DecidedByPlan])).CreateMachineAccessAsync(Model());

        access.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
    }

    private static IOrganizationPlans Without(params string[] features)
    {
        var plan = new OrganizationPlan(
            "org1",
            PlanState.Current,
            DateTimeOffset.UtcNow,
            PlatformFeatures.DecidedByPlan.Select(feature => new PlanFeature(feature, IsIncluded: !features.Contains(feature))));
        var plans = new Mock<IOrganizationPlans>(MockBehavior.Strict);
        plans.Setup(mock => mock.GetForNewAsync("org1", It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(ValueTask.FromResult(plan));
        return plans.Object;
    }

    private static MachineAccessCreate Model(MachineCredentialKind? kind = null, int? lifetimeDays = null, bool? useSharedCertificate = null)
    {
        return new MachineAccessCreate
        {
            Organization = "org1",
            Project = "proj1",
            Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead],
            CredentialKind = kind,
            CertificateLifetimeDays = lifetimeDays,
            UseSharedCertificate = useSharedCertificate,
        };
    }

    private void SetPolicy(MachineAuthenticationPolicy? policy)
    {
        _policyStore.Setup(store => store.GetAsync("org1", "proj1")).ReturnsAsync(policy);
    }

    private PolicyAwareMachineAccessService CreateService(MachineCredentialKind[]? turnedOff = null, IOrganizationPlans? plans = null, IDeploymentAvailability? availability = null)
    {
        var settings = TestCertificateHelper.DefaultOptions;
        settings.DisabledCredentialKinds = turnedOff ?? [];
        var options = Options.Create(settings);

        return new PolicyAwareMachineAccessService(
            new ApiKeyMachineAccessService(_hashStore.Object),
            new CertificateMachineAccessService(_authority.Object, options),
            _policyStore.Object,
            availability ?? new AppSettingsAvailability(options.Value),
            plans ?? UnlimitedOrganizationPlans.Instance,
            NullLogger<PolicyAwareMachineAccessService>.Instance);
    }

    // Everything is on until somebody asks for a kind that the platform turned off.
    private sealed class ArrivingAvailability(params MachineCredentialKind[] turnedOff) : IDeploymentAvailability
    {
        public DeploymentAvailability Current { get; private set; } = new(TestCertificateHelper.DefaultOptions);

        public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default)
        {
            Current = turnedOff.Contains(kind) ? new DeploymentAvailability(TestCertificateHelper.DefaultOptions, turnedOffKinds: turnedOff) : Current;
            return ValueTask.FromResult(Current);
        }

        public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
    }
}
