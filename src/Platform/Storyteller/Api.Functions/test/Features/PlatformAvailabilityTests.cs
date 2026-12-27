using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Features;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Sdk.Configuring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Features;

// What the deployment offers: the app settings, narrowed by the platform while the API runs, and what an instance answers
// before it has read the platform (424-458).
public sealed class PlatformAvailabilityTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly CapturingLogger<PlatformAvailability> _logger = new();
    private readonly TestRefreshers _refreshers = new();
    private readonly SettableSource _platform = new();
    private readonly MachineAuthenticationOptions _machineOptions = new();
    private readonly KeyValueOptions _keyValueOptions = new();

    [Fact]
    public void ThePlatform_NarrowsWhatTheAppSettingsOffer_WhileTheApiRuns()
    {
        _machineOptions.DisabledCredentialKinds = [MachineCredentialKind.Certificate];
        _keyValueOptions.DisabledProtections = [KeyValueProtection.Hsm];
        using var availability = Create();

        Kinds(availability).ShouldBe([MachineCredentialKind.Certificate]);

        _platform.Set(("Availability:MachineKinds:ClientCredentials", "false"), ("Availability:SecretLevels:Hyok", "false"));

        Kinds(availability).ShouldBe([MachineCredentialKind.Certificate, MachineCredentialKind.ClientCredentials]);
        availability.Current.DisabledProtections.ShouldBe([KeyValueProtection.Hsm, KeyValueProtection.Hyok]);

        _platform.Set();

        Kinds(availability).ShouldBe([MachineCredentialKind.Certificate]);
        availability.Current.DisabledProtections.ShouldBe([KeyValueProtection.Hsm]);
        Messages(LogLevel.Information).ShouldBe(
        [
            "The deployment has these features turned off now: Certificate, ClientCredentials, Hsm, Hyok.",
            "The deployment has these features turned off now: Certificate, Hsm.",
        ]);
    }

    // The app settings are the hard limit.
    [Fact]
    public void ThePlatform_CannotTurnOnWhatTheAppSettingsTurnOff()
    {
        _machineOptions.DisabledCredentialKinds = [MachineCredentialKind.ClientCredentials];
        _keyValueOptions.DisabledProtections = [KeyValueProtection.Byok];
        _platform.Set(("Availability:MachineKinds:ClientCredentials", "true"), ("Availability:SecretLevels:Byok", "true"));

        using var availability = Create();

        availability.Current.IsOffered(MachineCredentialKind.ClientCredentials).ShouldBeFalse();
        availability.Current.IsOffered(KeyValueProtection.Byok).ShouldBeFalse();
    }

    // Without its own machine the API could not read that it is on again.
    [Theory]
    [InlineData(MachineCredentialKind.Federated, null)]
    [InlineData(MachineCredentialKind.ApiKey, null)]
    [InlineData(MachineCredentialKind.ClientCredentials, MachineCredentialKind.ClientCredentials)]
    public void ThePlatform_CannotTurnOffWhatTheApiNeeds(MachineCredentialKind kind, MachineCredentialKind? ownKind)
    {
        _platform.Set(($"Availability:MachineKinds:{kind}", "false"));

        using var availability = Create(ownKind);

        availability.Current.IsOffered(kind).ShouldBeTrue();
        Messages(LogLevel.Warning).ShouldHaveSingleItem().ShouldContain($"Availability:MachineKinds:{kind} can't be turned off here");
    }

    // A poll that changes something else reads the section again.
    [Fact]
    public void AMistake_IsReportedOnceForAsLongAsItLasts()
    {
        _platform.Set(("Availability:SecretLevels:Vault", "false"));
        using var availability = Create();
        _platform.Set(("Availability:SecretLevels:Vault", "false"), ("Clients:Sform:SentryDsn", "changed"));
        Messages(LogLevel.Warning).Count.ShouldBe(1);

        _platform.Set();
        _platform.Set(("Availability:SecretLevels:Vault", "false"));

        Messages(LogLevel.Warning).Count.ShouldBe(2, "it was corrected in between");
        Messages(LogLevel.Information).ShouldBeEmpty("nothing was turned off");
    }

    // In its first seconds an instance does not know yet what the platform turns off, so a request that needs it waits.
    [Fact]
    public async Task BeforeTheFirstRead_ADecisionAboutASwitchableFeature_WaitsForIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var refresher = _refreshers.Add(StorytellerConfigurationOrigin.Empty);
        using var availability = Create();
        var kind = availability.GetForAsync(MachineCredentialKind.ClientCredentials, cancellationToken).AsTask();
        var level = availability.GetForAsync(KeyValueProtection.Hyok, cancellationToken).AsTask();

        await AdvanceAsync(TimeSpan.FromSeconds(2));
        kind.IsCompleted.ShouldBeFalse();
        level.IsCompleted.ShouldBeFalse();

        _platform.Set(("Availability:MachineKinds:ClientCredentials", "false"), ("Availability:SecretLevels:Hyok", "false"));
        refresher.Origin = StorytellerConfigurationOrigin.Platform;
        await AdvanceAsync(TimeSpan.FromSeconds(1));

        (await kind.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)).IsOffered(MachineCredentialKind.ClientCredentials).ShouldBeFalse();
        (await level.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)).IsOffered(KeyValueProtection.Hyok).ShouldBeFalse();
        Messages(LogLevel.Error).ShouldBeEmpty();
    }

    // The source says that it has a document a moment before the values are there.
    [Fact]
    public async Task TheEndOfTheFirstRead_WaitsForTheValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var refresher = _refreshers.Add(StorytellerConfigurationOrigin.Empty);
        using var availability = Create();
        refresher.Origin = StorytellerConfigurationOrigin.Platform;

        var kind = availability.GetForAsync(MachineCredentialKind.ClientCredentials, cancellationToken).AsTask();
        kind.IsCompleted.ShouldBeFalse();
        _platform.Set(("Availability:MachineKinds:ClientCredentials", "false"));
        await AdvanceAsync(TimeSpan.FromSeconds(1));

        (await kind.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)).IsOffered(MachineCredentialKind.ClientCredentials).ShouldBeFalse();
        availability.GetForAsync(MachineCredentialKind.CertificateAndApiKey, cancellationToken).IsCompletedSuccessfully.ShouldBeTrue("the wait is over for everybody");
    }

    // The first read is made with one of the locked kinds, and a public or standard value is what the API may need for it:
    // a wait here would be a wait for itself.
    [Fact]
    public async Task BeforeTheFirstRead_WhatThePlatformCannotTurnOff_NeverWaits()
    {
        _machineOptions.DisabledCredentialKinds = [MachineCredentialKind.Certificate];
        _refreshers.Add(StorytellerConfigurationOrigin.Empty);
        using var availability = Create(ownKind: MachineCredentialKind.ClientCredentials);

        foreach (var kind in new[] { MachineCredentialKind.Federated, MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials, MachineCredentialKind.Certificate })
        {
            availability.GetForAsync(kind, TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue($"{kind} is locked or off already");
        }

        foreach (var protection in new[] { KeyValueProtection.Public, KeyValueProtection.Standard })
        {
            availability.GetForAsync(protection, TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
            await availability.EnsureOfferedAsync(protection, TestContext.Current.CancellationToken);
        }
    }

    // A platform that does not answer must not hold the requests for longer: the app settings decide then.
    [Fact]
    public async Task AFirstReadThatDoesNotCome_IsWaitedForOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _keyValueOptions.DisabledProtections = [KeyValueProtection.Hsm];
        _refreshers.Add(StorytellerConfigurationOrigin.Empty);
        using var availability = Create();
        var first = availability.GetForAsync(KeyValueProtection.Byok, cancellationToken).AsTask();

        await AdvanceAsync(PlatformAvailability.FirstReadTimeout + TimeSpan.FromSeconds(1));

        var current = await first.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        current.IsOffered(KeyValueProtection.Byok).ShouldBeTrue();
        current.IsOffered(KeyValueProtection.Hsm).ShouldBeFalse();
        availability.GetForAsync(KeyValueProtection.Hyok, cancellationToken).IsCompletedSuccessfully.ShouldBeTrue("the time is over for everybody");
        Messages(LogLevel.Error).ShouldHaveSingleItem().ShouldContain("has not been read 10 seconds after the start");

        // The read succeeds later, and counts from then on.
        _platform.Set(("Availability:SecretLevels:Byok", "false"));
        (await availability.GetForAsync(KeyValueProtection.Byok, cancellationToken)).IsOffered(KeyValueProtection.Byok).ShouldBeFalse();
    }

    [Theory]
    [InlineData(StorytellerConfigurationOrigin.Platform)]
    [InlineData(StorytellerConfigurationOrigin.Cache)]
    public void OnceADocumentIsThere_NothingWaits(StorytellerConfigurationOrigin origin)
    {
        _refreshers.Add(origin);
        using var availability = Create();

        availability.GetForAsync(MachineCredentialKind.ClientCredentials, TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public void WithoutItsOwnConfiguration_NothingWaits()
    {
        using var availability = Create();

        availability.GetForAsync(MachineCredentialKind.ClientCredentials, TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
        availability.GetForAsync(KeyValueProtection.Hyok, TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Theory]
    [InlineData(MachineCredentialKind.ClientCredentials, true)]
    [InlineData(MachineCredentialKind.Federated, false)]
    [InlineData(null, false)]
    public async Task TheStart_WarnsWhenTheAppSettingsTurnOffTheOwnMachine(MachineCredentialKind? ownKind, bool warns)
    {
        _machineOptions.DisabledCredentialKinds = [MachineCredentialKind.ClientCredentials];
        using var availability = Create(ownKind);

        await availability.StartAsync(TestContext.Current.CancellationToken);
        await availability.StopAsync(TestContext.Current.CancellationToken);

        Messages(LogLevel.Warning).Count.ShouldBe(warns ? 1 : 0);
    }

    private static IReadOnlyList<MachineCredentialKind> Kinds(IDeploymentAvailability availability) => availability.Current.MachineAuthentication.DisabledCredentialKinds;

    private PlatformAvailability Create(MachineCredentialKind? ownKind = null)
    {
        return new PlatformAvailability(
            new ConfigurationBuilder().Add(_platform).Build(),
            Options.Create(_machineOptions),
            Options.Create(_keyValueOptions),
            _refreshers,
            _time,
            _logger,
            ownKind);
    }

    private List<string> Messages(LogLevel level) => _logger.Entries.Where(entry => entry.Level == level).Select(entry => entry.Message).ToList();

    // In small steps: every step ends one delay of the wait, whose continuation starts the next one.
    private async Task AdvanceAsync(TimeSpan time)
    {
        for (var passed = TimeSpan.Zero; passed < time; passed += TimeSpan.FromMilliseconds(100))
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    // A configuration source that the test sets, with the reload of a poll.
    private sealed class SettableSource : ConfigurationProvider, IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

        public void Set(params (string Key, string? Value)[] entries)
        {
            Data = entries.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);
            OnReload();
        }
    }

    private sealed class TestRefreshers : IStorytellerConfigurationRefresherProvider
    {
        private readonly List<IStorytellerConfigurationRefresher> _refreshers = [];

        public IReadOnlyList<IStorytellerConfigurationRefresher> Refreshers => _refreshers;

        public TestRefresher Add(StorytellerConfigurationOrigin origin)
        {
            var refresher = new TestRefresher { Origin = origin };
            _refreshers.Add(refresher);
            return refresher;
        }
    }

    private sealed class TestRefresher : IStorytellerConfigurationRefresher
    {
        public StorytellerConfigurationOrigin Origin { get; set; }

        public bool IsRolledBack { get; set; }

        public string ActiveKey => Status.ActiveKey;

        public StorytellerConfigurationStatus Status => new() { ActiveKey = "@42dotnet.main.default.exe.42.storyteller.system", Origin = Origin, IsRolledBack = IsRolledBack };

        public Task<bool> TryRefreshAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task SwitchKeyAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
