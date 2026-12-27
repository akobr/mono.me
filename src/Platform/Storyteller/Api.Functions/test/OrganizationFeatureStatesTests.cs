using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Federation;
using _42.Platform.Storyteller.Api.Features;
using _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;
using _42.Platform.Storyteller.Api.V1.Models;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class OrganizationFeatureStatesTests
{
    private static readonly DateTimeOffset LastDay = FixedPlans.Now.AddDays(60);

    private readonly SwitchableAvailability _availability = new();
    private readonly FixedPlans _plans = new();

    // Every name, once and in the same order in every answer: a client may show them as they come.
    [Fact]
    public async Task EverythingOfferedAndIncluded_IsAvailable_ButWhatDoesNotExistYet()
    {
        var features = await GetAsync();

        features.Features.Select(feature => feature.Name).ShouldBe(PlatformFeatures.All);
        features.Features.Where(feature => feature.State != OrganizationFeatureStates.Available).Select(feature => (feature.Name, feature.State))
            .ShouldBe([(PlatformFeatures.ExternalStores, OrganizationFeatureStates.NotOffered), (PlatformFeatures.Sso, OrganizationFeatureStates.NotOffered)]);
        features.MachineCredentialKinds.Select(kind => (kind.Name, kind.State))
            .ShouldBe(Enum.GetNames<MachineCredentialKind>().Select(name => (name, OrganizationFeatureStates.Available)));
        features.SecretProtections.Select(level => (level.Name, level.State))
            .ShouldBe(new[] { "Standard", "Hsm", "Byok", "Hyok" }.Select(name => (name, OrganizationFeatureStates.Available)));
    }

    [Fact]
    public async Task WhatTheDeploymentTurnedOff_IsNotOffered_WhateverThePlanSays()
    {
        _availability.TurnOff(MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey);
        _plans.Without(PlatformFeatures.Certificates, LastDay);

        var features = await GetAsync();

        Find(features.Features, PlatformFeatures.Certificates).ShouldBe(new FeatureState { Name = PlatformFeatures.Certificates, State = OrganizationFeatureStates.NotOffered });
        Find(features.MachineCredentialKinds, "Certificate").State.ShouldBe(OrganizationFeatureStates.NotOffered);
        Find(features.MachineCredentialKinds, "CertificateAndApiKey").State.ShouldBe(OrganizationFeatureStates.NotOffered);
        Find(features.MachineCredentialKinds, "ApiKey").State.ShouldBe(OrganizationFeatureStates.Available);
    }

    // One of the two kinds is enough for the feature.
    [Fact]
    public async Task AFeatureOfTwoKinds_IsOfferedWithOneOfThem()
    {
        _availability.TurnOff(MachineCredentialKind.Certificate);

        var features = await GetAsync();

        Find(features.Features, PlatformFeatures.Certificates).State.ShouldBe(OrganizationFeatureStates.Available);
        Find(features.MachineCredentialKinds, "Certificate").State.ShouldBe(OrganizationFeatureStates.NotOffered);
        Find(features.MachineCredentialKinds, "CertificateAndApiKey").State.ShouldBe(OrganizationFeatureStates.Available);
    }

    // The same answers as the writes: a level without a provider and a kind without its service can't be created. The
    // clients encrypt Hyok values, so the API needs nothing for them.
    [Fact]
    public async Task WhatTheDeploymentHasNothingFor_IsNotOffered()
    {
        var states = new OrganizationFeatureStates(_availability, _plans, [new Provider(KeyValueProtection.Standard)]);

        var features = await states.GetAsync("acme", OrganizationTypes.Commercial, TestContext.Current.CancellationToken);

        features.SecretProtections.Select(level => (level.Name, level.State)).ShouldBe(
        [
            ("Standard", OrganizationFeatureStates.Available),
            ("Hsm", OrganizationFeatureStates.NotOffered),
            ("Byok", OrganizationFeatureStates.NotOffered),
            ("Hyok", OrganizationFeatureStates.Available),
        ]);
        features.MachineCredentialKinds.Where(kind => kind.State == OrganizationFeatureStates.NotOffered).Select(kind => kind.Name)
            .ShouldBe(["ClientCredentials", "Federated"], ignoreOrder: true);
    }

    // Only machines have a last day: existing secrets go on without an end.
    [Fact]
    public async Task WhatThePlanDoesNotInclude_IsNotInPlan_WithTheLastDayOfItsMachines()
    {
        _plans.Without(PlatformFeatures.Certificates, LastDay)
            .Without(PlatformFeatures.Byok, LastDay)
            .With(new PlanFeature(PlatformFeatures.Hsm, IsIncluded: false, IsAddOn: true, WorksUntil: LastDay));

        var features = await GetAsync();

        var machines = new FeatureState { Name = "Certificate", State = OrganizationFeatureStates.NotInPlan, WorksUntil = LastDay };
        Find(features.MachineCredentialKinds, "Certificate").ShouldBe(machines);
        Find(features.MachineCredentialKinds, "CertificateAndApiKey").ShouldBe(machines with { Name = "CertificateAndApiKey" });
        Find(features.Features, PlatformFeatures.Certificates).ShouldBe(machines with { Name = PlatformFeatures.Certificates });
        Find(features.SecretProtections, "Byok").ShouldBe(new FeatureState { Name = "Byok", State = OrganizationFeatureStates.NotInPlan });
        Find(features.SecretProtections, "Hsm").ShouldBe(new FeatureState { Name = "Hsm", State = OrganizationFeatureStates.NotInPlan, IsAddOn = true });
    }

    [Fact]
    public async Task AnAddOn_SaysSoAndWhenItEnds()
    {
        _plans.With(new PlanFeature(PlatformFeatures.Hsm, IsIncluded: true, IsAddOn: true, ExpiresAt: LastDay));

        Find((await GetAsync()).SecretProtections, "Hsm")
            .ShouldBe(new FeatureState { Name = "Hsm", State = OrganizationFeatureStates.Available, IsAddOn = true, ExpiresAt = LastDay });
    }

    // What no plan decides carries nothing of a plan.
    [Fact]
    public async Task ApiKeysAndStandard_AreAvailableInEveryPlan()
    {
        foreach (var feature in PlatformFeatures.DecidedByPlan)
        {
            _plans.Without(feature, FixedPlans.Now);
        }

        var features = await GetAsync();

        Find(features.MachineCredentialKinds, "ApiKey").ShouldBe(new FeatureState { Name = "ApiKey", State = OrganizationFeatureStates.Available });
        Find(features.MachineCredentialKinds, "ClientCredentials").State.ShouldBe(OrganizationFeatureStates.Available);
        Find(features.SecretProtections, "Standard").ShouldBe(new FeatureState { Name = "Standard", State = OrganizationFeatureStates.Available });
    }

    [Theory]
    [InlineData(PlanState.None, "None")]
    [InlineData(PlanState.Current, "Current")]
    [InlineData(PlanState.LastKnown, "LastKnown")]
    [InlineData(PlanState.Unknown, "Unknown")]
    public async Task ThePlan_IsNamedWithItsState(PlanState state, string expected)
    {
        var plans = new FixedPlans { State = state, Name = "CommercialStarter", Title = "Commercial Starter", ExpiresAt = LastDay };

        var features = await States(plans).GetAsync("acme", OrganizationTypes.Commercial, TestContext.Current.CancellationToken);

        features.Plan.ShouldBe(new OrganizationPlanState { State = expected, Name = "CommercialStarter", Title = "Commercial Starter", ExpiresAt = LastDay });
        (features.Organization, features.Type).ShouldBe(("acme", OrganizationTypes.Commercial));
        plans.AskedForNew.ShouldBeEmpty("a page that shows the features creates nothing");
    }

    [Fact]
    public async Task WithoutPlans_EverythingOfferedIsAvailable()
    {
        var states = new OrganizationFeatureStates(_availability, UnlimitedOrganizationPlans.Instance, AllProviders());

        var features = await states.GetAsync("acme", OrganizationTypes.Personal, TestContext.Current.CancellationToken);

        features.Plan.ShouldBe(new OrganizationPlanState { State = "None" });
        features.SecretProtections.ShouldAllBe(level => level.State == OrganizationFeatureStates.Available);
    }

    private static FeatureState Find(IEnumerable<FeatureState> states, string name) => states.Single(state => state.Name == name);

    private static IEnumerable<IKeyEncryptionProvider> AllProviders()
    {
        return [new Provider(KeyValueProtection.Standard), new Provider(KeyValueProtection.Hsm), new Provider(KeyValueProtection.Byok)];
    }

    private Task<OrganizationFeatures> GetAsync()
    {
        return States(_plans).GetAsync("acme", OrganizationTypes.Commercial, TestContext.Current.CancellationToken);
    }

    private OrganizationFeatureStates States(IOrganizationPlans plans)
    {
        return new OrganizationFeatureStates(
            _availability,
            plans,
            AllProviders(),
            (IIdentityProviderMachineAccessService)TripwireProxy.Create(typeof(IIdentityProviderMachineAccessService)),
            (IFederatedMachineAccessService)TripwireProxy.Create(typeof(IFederatedMachineAccessService)));
    }

    // Only asked which level it is for.
    private sealed class Provider(KeyValueProtection protection) : IKeyEncryptionProvider
    {
        public KeyValueProtection Protection => protection;

        public Task<ProtectionKeyInfo> EnsureKeyAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<WrappedDataKey> WrapAsync(KeyValueScope scope, KeyValuePolicy policy, ReadOnlyMemory<byte> dataKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<byte[]> UnwrapAsync(KeyValueScope scope, KeyValuePolicy policy, EncryptedValue value, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProtectionKeyInfo> GetKeyInfoAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProtectionKeyInfo> RotateAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
