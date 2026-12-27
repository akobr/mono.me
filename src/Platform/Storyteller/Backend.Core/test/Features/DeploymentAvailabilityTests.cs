using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

// What a deployment offers: its app settings, and what the platform turns off on top of them (424-458).
public class DeploymentAvailabilityTests
{
    [Fact]
    public void WithoutSettings_EverythingIsOffered()
    {
        var availability = new DeploymentAvailability(new MachineAuthenticationOptions());

        Enum.GetValues<MachineCredentialKind>().ShouldAllBe(kind => availability.IsOffered(kind));
        Enum.GetValues<KeyValueProtection>().ShouldAllBe(protection => availability.IsOffered(protection));
        availability.DisabledProtections.ShouldBeEmpty();
    }

    // The app settings are the hard limit: the platform adds to what is off, and never takes anything away from it.
    [Fact]
    public void TheKinds_AreTheUnionOfTheAppSettingsAndThePlatform()
    {
        var options = new MachineAuthenticationOptions
        {
            DisabledCredentialKinds = [MachineCredentialKind.ClientCredentials],
            CertificateHeaderName = "X-Certificate",
            CertificateLifetimeDays = 90,
        };

        var availability = new DeploymentAvailability(options, turnedOffKinds: [MachineCredentialKind.Certificate, MachineCredentialKind.ClientCredentials]);

        availability.MachineAuthentication.DisabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate, MachineCredentialKind.ClientCredentials]);
        availability.IsOffered(MachineCredentialKind.Certificate).ShouldBeFalse();
        availability.IsOffered(MachineCredentialKind.ApiKey).ShouldBeTrue();
        availability.MachineAuthentication.CertificateHeaderName.ShouldBe("X-Certificate", "the other settings follow");
        availability.MachineAuthentication.CertificateLifetimeDays.ShouldBe(90);
        options.DisabledCredentialKinds.ShouldBe([MachineCredentialKind.ClientCredentials], "the settings of the process stay as they are");
    }

    [Fact]
    public void TheLevels_AreDistinctInEnumOrder_AndNeverPublicOrStandard()
    {
        var availability = new DeploymentAvailability(
            new MachineAuthenticationOptions(),
            [KeyValueProtection.Hyok, KeyValueProtection.Public, KeyValueProtection.Byok, KeyValueProtection.Standard, KeyValueProtection.Hyok]);

        availability.DisabledProtections.ShouldBe([KeyValueProtection.Byok, KeyValueProtection.Hyok]);
        availability.IsOffered(KeyValueProtection.Public).ShouldBeTrue();
        availability.IsOffered(KeyValueProtection.Standard).ShouldBeTrue();
        availability.IsOffered(KeyValueProtection.Hsm).ShouldBeTrue();
        availability.IsOffered(KeyValueProtection.Byok).ShouldBeFalse();
    }

    // The names are stored in plans and on organizations, and clients compare them, so none may change.
    [Fact]
    public void TheFeatures_KeepTheirNames()
    {
        PlatformFeatures.All.ShouldBe(["ApiKeys", "ClientCredentials", "FederatedMachines", "Certificates", "Hsm", "Byok", "Hyok", "ExternalStores", "Sso"]);
        PlatformFeatures.DecidedByPlan.ShouldBe(PlatformFeatures.All.Except([PlatformFeatures.ApiKeys, PlatformFeatures.ClientCredentials]));
        PlatformFeatures.IsDecidedByPlan(PlatformFeatures.ApiKeys).ShouldBeFalse();
        PlatformFeatures.IsDecidedByPlan("hyok").ShouldBeFalse("names are exact");
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, PlatformFeatures.ApiKeys)]
    [InlineData(MachineCredentialKind.Certificate, PlatformFeatures.Certificates)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, PlatformFeatures.Certificates)]
    [InlineData(MachineCredentialKind.ClientCredentials, PlatformFeatures.ClientCredentials)]
    [InlineData(MachineCredentialKind.Federated, PlatformFeatures.FederatedMachines)]
    public void EveryKind_IsOneFeature(MachineCredentialKind kind, string feature)
    {
        PlatformFeatures.Of(kind).ShouldBe(feature);
    }

    [Theory]
    [InlineData(KeyValueProtection.Public, null)]
    [InlineData(KeyValueProtection.Standard, null)]
    [InlineData(KeyValueProtection.Hsm, PlatformFeatures.Hsm)]
    [InlineData(KeyValueProtection.Byok, PlatformFeatures.Byok)]
    [InlineData(KeyValueProtection.Hyok, PlatformFeatures.Hyok)]
    public void OnlyTheLevelsAboveStandard_AreFeatures(KeyValueProtection protection, string? feature)
    {
        PlatformFeatures.Of(protection).ShouldBe(feature);
        DeploymentAvailability.IsSwitchable(protection).ShouldBe(feature is not null);
    }

    [Fact]
    public async Task EnsureOffered_RefusesWithTheCodeOfTheDeployment()
    {
        var availability = new AppSettingsAvailability(
            new MachineAuthenticationOptions { DisabledCredentialKinds = [MachineCredentialKind.ClientCredentials] },
            new KeyValueOptions { DisabledProtections = [KeyValueProtection.Byok] });

        await availability.EnsureOfferedAsync(MachineCredentialKind.Federated, TestContext.Current.CancellationToken);
        await availability.EnsureOfferedAsync(KeyValueProtection.Standard, TestContext.Current.CancellationToken);

        var kind = await Should.ThrowAsync<ConflictException>(async () => await availability.EnsureOfferedAsync(MachineCredentialKind.ClientCredentials, TestContext.Current.CancellationToken));
        var level = await Should.ThrowAsync<ConflictException>(async () => await availability.EnsureOfferedAsync(KeyValueProtection.Byok, TestContext.Current.CancellationToken));

        kind.ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        kind.Message.ShouldBe("This deployment doesn't offer machines with client credentials (ClientCredentials).");
        level.ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        level.Message.ShouldBe("This deployment doesn't offer the protection level 'Byok' now. The stored values are kept, but none can be read or written.");
    }

    [Theory]
    [InlineData(new KeyValueProtection[0], true)]
    [InlineData(new[] { KeyValueProtection.Hsm, KeyValueProtection.Byok, KeyValueProtection.Hyok }, true)]
    [InlineData(new[] { KeyValueProtection.Standard }, false)]
    [InlineData(new[] { KeyValueProtection.Hsm, KeyValueProtection.Public }, false)]
    [InlineData(new[] { (KeyValueProtection)99 }, false)]
    public void TheAppSettings_TakeOnlyTheLevelsThatCanBeTurnedOff(KeyValueProtection[] disabled, bool isValid)
    {
        KeyValueOptions.HasValidDisabledProtections(new KeyValueOptions { DisabledProtections = disabled }).ShouldBe(isValid);
    }

    // A host that registered its own keeps it, in whatever order the parts are added.
    [Fact]
    public void TheRegistration_LeavesTheOneOfTheHost()
    {
        var own = new AppSettingsAvailability();
        using var withOwn = new ServiceCollection().AddSingleton<IDeploymentAvailability>(own).TryAddDeploymentAvailability().BuildServiceProvider();
        using var services = new ServiceCollection()
            .Configure<MachineAuthenticationOptions>(options => options.DisabledCredentialKinds = [MachineCredentialKind.Certificate])
            .Configure<KeyValueOptions>(options => options.DisabledProtections = [KeyValueProtection.Hyok])
            .TryAddDeploymentAvailability()
            .TryAddDeploymentAvailability()
            .BuildServiceProvider();

        withOwn.GetRequiredService<IDeploymentAvailability>().ShouldBeSameAs(own);
        var current = services.GetServices<IDeploymentAvailability>().ShouldHaveSingleItem().Current;
        current.IsOffered(MachineCredentialKind.Certificate).ShouldBeFalse();
        current.IsOffered(KeyValueProtection.Hyok).ShouldBeFalse();
    }
}
