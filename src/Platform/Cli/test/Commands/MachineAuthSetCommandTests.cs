using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands;
using _42.Platform.Cli.Commands.MachineAccess;
using _42.Platform.Cli.UnitTests.Commands.KeyValues;
using _42.Platform.Storyteller.Sdk;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

public class MachineAuthSetCommandTests
{
    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new();
    private readonly Mock<IKeyValuesApiClient> _keyValues = new();
    private readonly Mock<ICommandContext> _context = new();
    private MachineAuthenticationPolicy? _sent;

    public MachineAuthSetCommandTests()
    {
        _context.SetupGet(context => context.OrganizationName).Returns("org1");
        _context.SetupGet(context => context.ProjectName).Returns("proj1");
        _accessApi
            .Setup(api => api.SetMachineAuthenticationAsync(It.IsAny<string>(), It.IsAny<MachineAuthenticationPolicy>()))
            .Callback((string _, MachineAuthenticationPolicy policy, CancellationToken _) => _sent = policy)
            .ReturnsAsync((string _, MachineAuthenticationPolicy policy, CancellationToken _) => policy);
    }

    [Theory]
    [InlineData("client-credentials")]
    [InlineData("ClientCredentials")]
    [InlineData("clientcredentials")]
    public async Task ClientCredentialsSpellings_EnableTheClientCredentialsKind(string value)
    {
        var exitCode = await Execute([value]);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _accessApi.Verify(api => api.SetMachineAuthenticationAsync("org1.proj1", It.IsAny<MachineAuthenticationPolicy>()), Times.Once);
        _sent!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ClientCredentials]);
        _sent.CredentialKind.ShouldBe(MachineAuthenticationPolicyCredentialKind.ClientCredentials);
    }

    [Fact]
    public async Task KebabCaseOfAnotherKind_IsParsedToo()
    {
        await Execute(["certificate-and-api-key"]);

        _sent!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.CertificateAndApiKey]);
    }

    [Theory]
    [InlineData("federated")]
    [InlineData("Federated")]
    [InlineData("FEDERATED")]
    public async Task FederatedSpellings_EnableTheFederatedKind(string value)
    {
        var exitCode = await Execute(["api-key", value], defaultKind: "api-key");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _sent!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Federated]);
        _sent.CredentialKind.ShouldBe(MachineAuthenticationPolicyCredentialKind.ApiKey);
    }

    [Fact]
    public async Task UnknownKind_NamesEveryKindInTheMessage()
    {
        await Execute(["oauth"]);

        _console.Lines.ShouldContain("! Unknown credential kind 'oauth'. Use ApiKey, Certificate, CertificateAndApiKey, ClientCredentials, or Federated.");
    }

    [Fact]
    public async Task SeveralKinds_AreEnabledAndTheFirstIsTheDefault()
    {
        await Execute(["certificate", "api-key,client-credentials", "certificate"], lifetimeDays: 90);

        _sent!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate, MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        _sent.CredentialKind.ShouldBe(MachineAuthenticationPolicyCredentialKind.Certificate);
        _sent.CertificateLifetimeDays.ShouldBe(90);
        Line("Enabled kinds:").ShouldEndWith("Certificate, ApiKey, ClientCredentials");
        Line("Certificate lifetime:").ShouldEndWith("90 days");
    }

    [Fact]
    public async Task DefaultKind_PicksTheDefaultAmongTheEnabledKinds()
    {
        await Execute(["api-key", "certificate"], defaultKind: "certificate");

        _sent!.CredentialKind.ShouldBe(MachineAuthenticationPolicyCredentialKind.Certificate);
        _sent.CertificateLifetimeDays.ShouldBeNull();
    }

    [Theory]
    [InlineData("client-credentials")]
    [InlineData("oauth")]
    public async Task DefaultKindThatIsNotEnabled_FailsWithoutCallingTheServer(string defaultKind)
    {
        var exitCode = await Execute(["api-key"], defaultKind: defaultKind);

        exitCode.ShouldBe(ExitCodes.ERROR_INPUT_PARSING);
        _accessApi.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DefaultKindOrLifetimeWithoutKinds_FailsWithoutCallingTheServer()
    {
        (await Execute(null, lifetimeDays: 30)).ShouldBe(ExitCodes.ERROR_INPUT_PARSING);
        (await Execute(null, defaultKind: "api-key")).ShouldBe(ExitCodes.ERROR_INPUT_PARSING);
        _accessApi.VerifyNoOtherCalls();
    }

    // Enum.TryParse accepts any number; only the named kinds may reach the server.
    [Theory]
    [InlineData("7")]
    [InlineData("42")]
    [InlineData("oauth")]
    public async Task UnknownKind_FailsWithoutCallingTheServer(string value)
    {
        var exitCode = await Execute(["api-key", value]);

        exitCode.ShouldBe(ExitCodes.ERROR_INPUT_PARSING);
        _accessApi.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task WithoutOptions_PrintsTheCurrentPolicy()
    {
        _accessApi
            .Setup(api => api.GetMachineAuthenticationAsync("org1.proj1"))
            .ReturnsAsync(new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate],
                CredentialKind = MachineAuthenticationPolicyCredentialKind.ApiKey,
                CertificateLifetimeDays = 365,
            });

        var exitCode = await Execute(null);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Line("Enabled kinds:").ShouldEndWith("ApiKey, Certificate");
        Line("Default kind:").ShouldEndWith("ApiKey");
        Line("Certificate lifetime:").ShouldEndWith("365 days");
        _accessApi.Verify(api => api.SetMachineAuthenticationAsync(It.IsAny<string>(), It.IsAny<MachineAuthenticationPolicy>()), Times.Never);
        _keyValues.VerifyNoOtherCalls();
    }

    // The deployment turned off every kind the project asks for, and the API falls back to none.
    [Fact]
    public async Task WithoutOptions_APolicyWithoutAnyKind_SaysNone()
    {
        _accessApi.Setup(api => api.GetMachineAuthenticationAsync("org1.proj1")).ReturnsAsync(new MachineAuthenticationPolicy { EnabledCredentialKinds = [] });

        await Execute(null);

        Line("Enabled kinds:").ShouldEndWith(" none");
        Line("Default kind:").ShouldEndWith(" none");
    }

    // The API keeps the kinds that the deployment turned off, so the project has them again when it turns them on.
    [Fact]
    public async Task KindsTheDeploymentTurnedOff_AreNamed()
    {
        _accessApi.Setup(api => api.GetMachineAuthenticationAsync("org1.proj1")).ReturnsAsync(new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey],
            CredentialKind = MachineAuthenticationPolicyCredentialKind.ApiKey,
            TurnedOffCredentialKinds = [TurnedOffCredentialKinds.Certificate, TurnedOffCredentialKinds.ClientCredentials],
        });

        (await Execute(null)).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines.ShouldBe([
            "! Machine authentication policy of org1.proj1:",
            "  Enabled kinds:        ApiKey",
            "  Default kind:         ApiKey",
            "  Turned off:           Certificate, ClientCredentials (not offered by this deployment now, kept by the project)",
        ]);
        _accessApi.Verify(api => api.GetOrganizationFeaturesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Shown by the read and after a change: the enabled kinds alone, with until when their machines work.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KindsThatLeftThePlan_SayUntilWhenTheirMachinesWork(bool sets)
    {
        var future = new DateTimeOffset(2100, 2, 25, 0, 0, 0, TimeSpan.Zero);
        var past = new DateTimeOffset(2026, 2, 25, 0, 0, 0, TimeSpan.Zero);
        SetupPolicy(MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.Federated);
        _accessApi.Setup(api => api.GetOrganizationFeaturesAsync("org1.proj1", It.IsAny<CancellationToken>())).ReturnsAsync(new OrganizationFeatures
        {
            MachineCredentialKinds =
            [
                new FeatureState { Name = "ApiKey", State = "Available" },
                new FeatureState { Name = "Certificate", State = "NotInPlan", WorksUntil = past },
                new FeatureState { Name = "CertificateAndApiKey", State = "NotInPlan", WorksUntil = past },
                new FeatureState { Name = "Federated", State = "NotInPlan", WorksUntil = future },
            ],
        });

        (await Execute(sets ? ["api-key", "certificate", "federated"] : null)).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines.TakeLast(2).ShouldBe([
            $"  Not in the plan:      Certificate (existing machines worked until {past.ToLocalTime():yyyy-MM-dd HH:mm})",
            $"  Not in the plan:      Federated (existing machines work until {future.ToLocalTime():yyyy-MM-dd HH:mm})",
        ]);
    }

    [Theory]
    [InlineData(typeof(ApiException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task FeaturesThatCannotBeRead_LeaveThePolicyAsItIs(Type failure)
    {
        SetupPolicy(MachineCredentialKind.Federated);
        _accessApi.Setup(api => api.GetOrganizationFeaturesAsync("org1.proj1", It.IsAny<CancellationToken>())).ThrowsAsync(Failure(failure));

        (await Execute(null)).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines[^1].ShouldBe("  Default kind:         ApiKey");
    }

    // Turning off the last kind of the machines that get secrets never opens the secrets: they stay closed, and the
    // command says so and how to open them.
    [Fact]
    public async Task ChosenMachinesWithoutAnEnabledKind_AreAWarning()
    {
        SetupKeyValuePolicy(SecretDeliveryOptionAvailability.NotOffered, SecretDeliveryKinds.Federated);

        var exitCode = await Execute(["api-key"]);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.TakeLast(2).ShouldBe(
        [
            "! No machine gets the secrets of this project: it gives them only to federated machines, and no credential kind of such machines is enabled.",
            "To open them, an Administrator adds a kind for them that this deployment offers (Federated) to the kinds of 'sform account machine machine-auth -k', or changes which machines get secrets with 'sform story kv policy set --secrets-for'.",
        ]);
    }

    [Fact]
    public async Task OneOfTwoChoicesWithoutAnEnabledKind_IsAWarningAboutItsMachines()
    {
        SetupKeyValuePolicy(SecretDeliveryOptionAvailability.NotEnabledInProject, SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated);

        await Execute(["api-key", "federated"]);

        _console.Lines.TakeLast(2).ShouldBe(
        [
            "! The secrets stay closed for machines with a certificate: no credential kind of such machines is enabled.",
            "To open them, an Administrator adds a kind for them that this deployment offers (Certificate or CertificateAndApiKey) to the kinds of 'sform account machine machine-auth -k', or changes which machines get secrets with 'sform story kv policy set --secrets-for'.",
        ]);
    }

    // What the deployment does not offer is not recommended.
    [Fact]
    public async Task ChosenCertificatesThatTheDeploymentDoesNotOffer_AreNotRecommended()
    {
        SetupKeyValuePolicy(SecretDeliveryOptionAvailability.NotOffered, SecretDeliveryKinds.Certificate);

        await Execute(["api-key"]);

        _console.Lines[^1].ShouldBe("To open them, an Administrator changes which machines get secrets with 'sform story kv policy set --secrets-for'.");
    }

    [Theory]
    [InlineData(new SecretDeliveryKinds[0])]
    [InlineData(new[] { SecretDeliveryKinds.Certificate })]
    [InlineData(new[] { SecretDeliveryKinds.Federated })]
    [InlineData(new[] { SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated })]
    public async Task ChoicesWithAnEnabledKind_AreNoWarning(SecretDeliveryKinds[] kinds)
    {
        SetupKeyValuePolicy(SecretDeliveryOptionAvailability.Available, kinds);

        await Execute(["federated", "certificate-and-api-key"]);

        _console.Lines[^1].ShouldBe("  Default kind:         Federated");
    }

    // The change is done: a policy that can't be read costs the warning, not the command.
    [Theory]
    [InlineData(typeof(ApiException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(AuthenticationException))]
    public async Task KeyValuePolicyThatCannotBeRead_DoesNotFailTheCommand(Type failure)
    {
        _keyValues.Setup(api => api.GetKeyValuePolicyAsync("org1", "proj1", It.IsAny<CancellationToken>())).ThrowsAsync(Failure(failure));

        var exitCode = await Execute(["api-key"]);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines[^1].ShouldBe("  Default kind:         ApiKey");
    }

    internal static Exception Failure(Type type)
    {
        return type == typeof(ApiException) ? KeyValueTestContext.Error(HttpStatusCode.Unauthorized, "No access.", null)
            : type == typeof(AuthenticationException) ? new AuthenticationException(AuthenticationFailureReason.ServiceError, "The sign-in could not be renewed.")
            : (Exception)Activator.CreateInstance(type)!;
    }

    private void SetupPolicy(params MachineCredentialKind[] kinds)
    {
        _accessApi.Setup(api => api.GetMachineAuthenticationAsync("org1.proj1")).ReturnsAsync(new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = kinds,
            CredentialKind = MachineAuthenticationPolicyCredentialKind.ApiKey,
        });
    }

    private void SetupKeyValuePolicy(SecretDeliveryOptionAvailability certificate, params SecretDeliveryKinds[] kinds)
    {
        _keyValues.Setup(api => api.GetKeyValuePolicyAsync("org1", "proj1", It.IsAny<CancellationToken>())).ReturnsAsync(new KeyValuePolicy
        {
            SecretDeliveryKinds = kinds,
            RequireMtlsForSecretDelivery = kinds.Length > 0,
            SecretDeliveryOptions = KeyValueTestContext.SecretDeliveryOptions(certificate, SecretDeliveryOptionAvailability.NotEnabledInProject),
        });
    }

    private string Line(string start)
    {
        return _console.Lines.Single(line => line.TrimStart().StartsWith(start));
    }

    private Task<int> Execute(string[]? credentialKinds, string? defaultKind = null, int? lifetimeDays = null)
    {
        var command = new MachineAuthSetCommand(_console.Object, _context.Object, _accessApi.Object, _keyValues.Object)
        {
            CredentialKind = credentialKinds,
            DefaultKind = defaultKind,
            CertificateLifetimeDays = lifetimeDays,
        };

        return command.OnExecuteAsync();
    }
}
