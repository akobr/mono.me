using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands.AccessPoints;
using _42.Platform.Cli.Configuration;
using _42.Platform.Storyteller.Sdk;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// account points get lists the members, then the type, the plan and the features of the organization, as far as the API
// says them.
public class AccessPointGetCommandTests
{
    private static readonly DateTimeOffset Future = new(2100, 12, 31, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Past = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new(MockBehavior.Strict);

    public AccessPointGetCommandTests()
    {
        _accessApi.Setup(api => api.GetAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new _42.Platform.Storyteller.Sdk.Account
        {
            Id = "ada",
            AccessMap = new Dictionary<string, AccountRole> { ["acme"] = AccountRole.Owner, ["acme.web"] = AccountRole.Administrator },
        });
    }

    [Fact]
    public async Task EverythingAvailable_IsOneLine()
    {
        APoint("acme", "Commercial");
        Features("acme", new OrganizationFeatures
        {
            Organization = "acme",
            Type = "Commercial",
            Plan = new OrganizationPlanState { State = "None" },
            Features = [State("ApiKeys"), State("Sso")],
            MachineCredentialKinds = [State("ApiKey"), State("Federated")],
            SecretProtections = [State("Standard"), State("Hsm")],
        });

        (await Execute("acme")).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines.ShouldBe([
            string.Empty,
            "# Access point acme",
            " - ada [Owner]",
            " - bob [Reader]",
            string.Empty,
            "# Organization acme",
            "  Type: Commercial",
            "  Features: all available",
        ]);
    }

    // No platform has the two yet, so the answer of today never says that everything is available.
    [Fact]
    public async Task WhatDoesNotExistYet_IsListed()
    {
        APoint("acme", "Commercial");
        Features("acme", new OrganizationFeatures
        {
            Organization = "acme",
            Type = "Commercial",
            Plan = new OrganizationPlanState { State = "None" },
            Features = [State("ApiKeys"), State("ExternalStores", "NotOffered"), State("Sso", "NotOffered")],
            MachineCredentialKinds = [State("ApiKey")],
            SecretProtections = [State("Standard")],
        });

        (await Execute("acme")).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines.TakeLast(3).ShouldBe([
            "  Not available:",
            "   - External stores: not offered by this deployment",
            "   - Single sign-on: not offered by this deployment",
        ]);
    }

    // The key of the read is the project's: a member of one project has no role on the organization.
    [Fact]
    public async Task AProject_ShowsWhatItsOrganizationCannotUse_AndWhatComesFromAnAddOn()
    {
        APoint("acme.web", null);
        Features("acme.web", new OrganizationFeatures
        {
            Organization = "acme",
            Type = "Commercial",
            Plan = new OrganizationPlanState { State = "Current", Name = "CommercialBusiness", Title = "Business", ExpiresAt = Future },
            Features =
            [
                State("ApiKeys"),
                State("ClientCredentials", "NotOffered"),
                State("FederatedMachines", "NotInPlan", worksUntil: Future),
                State("Certificates", "NotInPlan", worksUntil: Past),
                State("Hsm", isAddOn: true, expiresAt: Future),
                State("Byok", "NotInPlan", isAddOn: true),
                State("Hyok", "NotInPlan"),
                State("ExternalStores", "NotInPlan", isAddOn: true),
                State("Sso", "NotOffered"),
            ],
            MachineCredentialKinds =
            [
                State("ApiKey"),
                State("Certificate", "NotInPlan", isAddOn: true, worksUntil: Past),
                State("CertificateAndApiKey", "NotInPlan"),
                State("ClientCredentials", "NotOffered"),
                State("Federated", "NotInPlan", worksUntil: Future),
            ],
            SecretProtections =
            [
                State("Standard"),
                State("Hsm", isAddOn: true, expiresAt: Future),
                State("Byok", "NotInPlan", isAddOn: true),
                State("Hyok", "NotInPlan"),
            ],
        });

        (await Execute("acme.web")).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines[1].ShouldBe("# Access point acme.web");
        _console.Lines.SkipWhile(line => line != "# Organization acme").ShouldBe([
            "# Organization acme",
            "  Type: Commercial",
            $"  Plan: Business, until {Local(Future)}",
            "  Not available:",
            $"   - Machine kind Certificate: not in the plan, but an add-on can include it; existing machines worked until {Local(Past)}",
            "   - Machine kind CertificateAndApiKey: not in the plan; existing machines go on",
            "   - Machine kind ClientCredentials: not offered by this deployment",
            $"   - Machine kind Federated: not in the plan; existing machines work until {Local(Future)}",
            "   - Secret level Byok: not in the plan, but an add-on can include it; existing secrets go on",
            "   - Secret level Hyok: not in the plan; existing secrets go on",
            "   - External stores: not in the plan, but an add-on can include it",
            "   - Single sign-on: not offered by this deployment",
            "  From an add-on:",
            $"   - Secret level Hsm, until {Local(Future)}",
        ]);
    }

    [Theory]
    [InlineData("Current", "CommercialStarter", "Starter", "  Plan: Starter")]
    [InlineData("Current", "CommercialStarter", null, "  Plan: CommercialStarter")]
    [InlineData("LastKnown", "CommercialStarter", "Starter", "  Plan: Starter (the last known plan, the current one can't be read now)")]
    [InlineData("LastKnown", null, null, "  Plan: can't be read now; anything new follows the free plan, and what exists goes on")]
    [InlineData("Unknown", null, null, "  Plan: can't be read now; anything new follows the free plan, and what exists goes on")]
    [InlineData("None", null, null, null)]
    [InlineData("Frozen", "CommercialStarter", "Starter", null)]
    public async Task ThePlan_IsSaidInPlainWords(string state, string? name, string? title, string? expected)
    {
        APoint("acme", "Commercial");
        Features("acme", new OrganizationFeatures { Type = "Commercial", Plan = new OrganizationPlanState { State = state, Name = name, Title = title } });

        await Execute("acme");

        _console.Lines.Where(line => line.StartsWith("  Plan:", StringComparison.Ordinal)).ShouldBe(expected is null ? [] : [expected]);
    }

    // A state of a later API is no claim that the feature is available, or that it is not.
    [Fact]
    public async Task AnUnknownState_IsLeftOut()
    {
        APoint("acme", "Commercial");
        Features("acme", new OrganizationFeatures { Type = "Commercial", MachineCredentialKinds = [State("ApiKey"), State("Federated", "Paused")] });

        await Execute("acme");

        _console.Lines[^1].ShouldBe("  Type: Commercial");
    }

    // An older API has no such endpoint, and an older one still no type.
    [Theory]
    [InlineData(typeof(ApiException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(AuthenticationException))]
    public async Task FeaturesThatCannotBeRead_LeaveTheRestAsItIs(Type failure)
    {
        APoint("acme.web", null);
        _accessApi.Setup(api => api.GetOrganizationFeaturesAsync("acme.web", It.IsAny<CancellationToken>())).ThrowsAsync(MachineAuthSetCommandTests.Failure(failure));

        (await Execute("acme.web")).ShouldBe(ExitCodes.SUCCESS);

        _console.Lines.ShouldBe([string.Empty, "# Access point acme.web", " - ada [Owner]", " - bob [Reader]"]);
    }

    [Fact]
    public async Task WithoutTheFeatures_AnOrganizationStillHasItsType()
    {
        APoint("acme", "Personal");
        _accessApi.Setup(api => api.GetOrganizationFeaturesAsync("acme", It.IsAny<CancellationToken>())).ThrowsAsync(AnnotationCommandFixture.Error(404));

        await Execute("acme");

        _console.Lines.TakeLast(2).ShouldBe(["# Organization acme", "  Type: Personal"]);
    }

    private static FeatureState State(string name, string state = "Available", bool isAddOn = false, DateTimeOffset? expiresAt = null, DateTimeOffset? worksUntil = null)
    {
        return new FeatureState { Name = name, State = state, IsAddOn = isAddOn, ExpiresAt = expiresAt, WorksUntil = worksUntil };
    }

    private static string Local(DateTimeOffset time)
    {
        return time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private void APoint(string key, string? type)
    {
        _accessApi.Setup(api => api.GetAccessPointAsync(key, It.IsAny<CancellationToken>())).ReturnsAsync(new AccessPoint
        {
            Key = key,
            Type = type,
            AccessMap = new Dictionary<string, AccountRole> { ["bob"] = AccountRole.Reader, ["ada"] = AccountRole.Owner },
        });
    }

    private void Features(string key, OrganizationFeatures features)
    {
        _accessApi.Setup(api => api.GetOrganizationFeaturesAsync(key, It.IsAny<CancellationToken>())).ReturnsAsync(features);
    }

    private Task<int> Execute(string pointKey)
    {
        return new AccessPointGetCommand(_console.Object, _accessApi.Object, Options.Create(new AccessDefaultOptions())) { PointKey = pointKey }.OnExecuteAsync();
    }
}
