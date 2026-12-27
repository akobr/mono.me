using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static _42.Platform.Storyteller.Backend.Core.UnitTests.Features.PlanTestDocuments;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

public class OrganizationPlansTests
{
    private const string Org = "acme";

    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2027-03-01T00:00:00Z");

    private readonly FakeTimeProvider _time = new(Start);
    private readonly FakeSource _source = new();
    private readonly CapturingLogger<OrganizationPlans> _log = new();

    [Fact]
    public async Task TurnedOff_NothingIsRead()
    {
        var plans = Plans(options => options.Enabled = false);

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.None);
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Hsm, Cancellation);
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Certificate, Cancellation);

        _source.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task BeforeTheIntroduction_NoPlanDecides()
    {
        var plans = Plans(options => options.IntroducedAt = "2027-03-02T00:00:00Z");

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.None);
        _source.Reads.ShouldBe(0);

        _time.Advance(TimeSpan.FromDays(1));
        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Current);
    }

    // The API reads its own configuration as a machine of this organization, so a plan must never decide about it.
    [Fact]
    public async Task TheOrganizationOfTheOperator_HasEverything_AndNothingIsRead()
    {
        _source.Failure = new InvalidOperationException("down");
        var plans = Plans();

        (await plans.GetAsync("42dotnet", Cancellation)).State.ShouldBe(PlanState.None);
        await plans.EnsureIncludedAsync("42dotnet", MachineCredentialKind.Certificate, Cancellation);

        _source.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task APlan_IsReadOnceAMinute()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter")), Start);
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).Name.ShouldBe("CommercialStarter");
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialBusiness")), Start);
        _time.Advance(TimeSpan.FromSeconds(59));
        (await plans.GetAsync(Org, Cancellation)).Name.ShouldBe("CommercialStarter");
        _source.Reads.ShouldBe(3, "the definitions, the subscription and the organization");

        _time.Advance(TimeSpan.FromSeconds(1));
        (await plans.GetAsync(Org, Cancellation)).Name.ShouldBe("CommercialBusiness");
    }

    // Somebody who has just read the type must not get the plan of the other one with it.
    [Fact]
    public async Task ATypeThatChangedWithinTheMinute_IsReadAgain()
    {
        _source.Organizations[Org] = new OrganizationPlanFacts(OrganizationTypes.Personal) { ETag = "0" };
        var plans = Plans();
        (await plans.GetAsync(Org, OrganizationTypes.Personal, Cancellation)).Name.ShouldBe("PersonalFree");

        _source.Organizations[Org] = _source.Organizations[Org]! with { Type = OrganizationTypes.Commercial, TypeChangedAt = Start };
        (await plans.GetAsync(Org, Cancellation)).Name.ShouldBe("PersonalFree", "whoever doesn't know the type waits for the cache");
        (await plans.GetAsync(Org, OrganizationTypes.Commercial, Cancellation)).Name.ShouldBe("CommercialFree");

        var reads = _source.Reads;
        await plans.GetAsync(Org, OrganizationTypes.Commercial, Cancellation);
        _source.Reads.ShouldBe(reads, "what is known has the type now");
    }

    // The definitions are the same for everybody.
    [Fact]
    public async Task TheDefinitions_AreReadOnceForEveryOrganization()
    {
        _source.Organizations["other"] = new OrganizationPlanFacts(OrganizationTypes.Personal);
        var plans = Plans();

        await plans.GetAsync(Org, Cancellation);
        (await plans.GetAsync("other", Cancellation)).Name.ShouldBe("PersonalFree");

        _source.DefinitionReads.ShouldBe(1);
    }

    // The minute counts from the read of the definitions, also for an organization that asked later.
    [Fact]
    public async Task ADefinition_IsNeverOlderThanAMinute()
    {
        _source.Organizations["other"] = new OrganizationPlanFacts(OrganizationTypes.Personal);
        var plans = Plans();

        await plans.GetAsync(Org, Cancellation);
        _time.Advance(TimeSpan.FromSeconds(59));
        await plans.GetAsync("other", Cancellation);
        _source.DefinitionReads.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(1));
        await plans.GetAsync("other", Cancellation);
        _source.DefinitionReads.ShouldBe(2);
    }

    [Fact]
    public async Task AnEndWithinTheMinute_CountsAndIsRecorded()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter", Start.AddSeconds(30))), Start);
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).Includes(PlatformFeatures.FederatedMachines).ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(30));

        (await plans.GetAsync(Org, Cancellation)).Includes(PlatformFeatures.FederatedMachines).ShouldBeFalse();
        _source.Organizations[Org]!.Record!.EndedAt[PlatformFeatures.FederatedMachines].ShouldBe(Start.AddSeconds(30));
    }

    // The free plan that follows has what the plan didn't: a new machine waits until that is recorded too.
    [Fact]
    public async Task AnEndOfThePlanWithinTheMinute_IsRecordedBeforeANewMachine()
    {
        const string WithFederated = "\"FederatedMachines\": \"Included\", \"Certificates\": \"Included\", \"Byok\": \"Included\", \"ExternalStores\"";
        Definitions.ShouldContain(WithFederated);
        _source.DefinitionsText = Definitions.Replace(WithFederated, "\"ExternalStores\"", StringComparison.Ordinal);
        _source.Organizations[Org] = new OrganizationPlanFacts(OrganizationTypes.Personal) { ETag = "0" };
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("PersonalPlus", Start.AddSeconds(30))), Start);
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).Includes(PlatformFeatures.FederatedMachines).ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(30));
        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation);

        _source.Organizations[Org]!.Record!.Features.ShouldContain(PlatformFeatures.FederatedMachines);
    }

    // The last known plan decides until then, and it is kept for a failure's time only.
    [Fact]
    public async Task AnEndOfAPlanWithoutADefinition_IsRecordedBeforeANewMachine()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("Enterprise", Start.AddSeconds(5), (PlatformFeatures.FederatedMachines, null))), Start);
        _source.Organizations[Org] = new OrganizationPlanFacts(OrganizationTypes.Commercial)
        {
            Record = new OrganizationPlanRecord { Plan = "CommercialFree", Features = [], SeenAt = Start },
            ETag = "0",
        };
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.LastKnown);
        _time.Advance(TimeSpan.FromSeconds(6));
        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation);

        _source.Organizations[Org]!.Record!.Features.ShouldContain(PlatformFeatures.FederatedMachines);
    }

    // Somebody who just bought a plan doesn't wait for the cache.
    [Fact]
    public async Task ANewThing_ReadsThePlanAgainBeforeItIsRefused()
    {
        var plans = Plans();
        var refusal = await Should.ThrowAsync<ConflictException>(() => plans.EnsureIncludedAsync(Org, KeyValueProtection.Byok, Cancellation).AsTask());
        (refusal.ErrorCode, refusal.Message).ShouldBe((ErrorCodes.FeatureNotInPlan, "The plan of the organization 'acme' doesn't include the protection level 'Byok' (Byok)."));

        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialBusiness")), Start);
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Byok, Cancellation);

        // And once it is included, nothing is read again within the minute.
        var reads = _source.Reads;
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Byok, Cancellation);
        _source.Reads.ShouldBe(reads);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.ClientCredentials)]
    public async Task AKindThatNoPlanDecides_IsNeverRefusedOrRead(MachineCredentialKind kind)
    {
        var plans = Plans();

        await plans.EnsureIncludedAsync(Org, kind, Cancellation);
        await plans.EnsureMachineWorksAsync(Org, kind, Cancellation);
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Standard, Cancellation);
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Public, Cancellation);

        _source.Reads.ShouldBe(0);
    }

    // What a machine may rely on for its 60 days is on the organization before the machine exists.
    [Fact]
    public async Task ANewMachine_WaitsUntilThePlanIsRecorded()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter")), Start);
        _source.RefusedSaves = 2;
        var plans = Plans();

        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation);

        _source.Saves.ShouldBe(3);
        var record = _source.Organizations[Org]!.Record.ShouldNotBeNull();
        (record.Plan, record.SeenAt).ShouldBe(("CommercialStarter", Start));
        record.Features.ShouldBe([PlatformFeatures.FederatedMachines]);

        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation);
        _source.Saves.ShouldBe(3, "nothing changed since");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewMachine_WhosePlanCantBeRecorded_IsRefused(bool throws)
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter")), Start);
        _source.RefusedSaves = int.MaxValue;
        _source.SaveFailure = throws ? new InvalidOperationException("down") : null;
        var plans = Plans();

        (await Should.ThrowAsync<ConflictException>(() => plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation).AsTask()))
            .ErrorCode.ShouldBe(ErrorCodes.Conflict);

        // The machines that exist don't depend on the record.
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Federated, Cancellation);
    }

    [Fact]
    public async Task AMachine_GoesOnFor60DaysAfterItsFeatureEnded()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter")), Start);
        var plans = Plans();
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Federated, Cancellation);

        _time.Advance(TimeSpan.FromDays(10));
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialFree")), _time.GetUtcNow());
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Federated, Cancellation);
        await Should.ThrowAsync<ConflictException>(() => plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation).AsTask());

        _time.Advance(TimeSpan.FromDays(60) - TimeSpan.FromTicks(1));
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Federated, Cancellation);

        _time.Advance(TimeSpan.FromTicks(1));
        var refusal = await Should.ThrowAsync<AccessDeniedException>(() => plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Federated, Cancellation).AsTask());
        refusal.ErrorCode.ShouldBe(ErrorCodes.FeatureNotInPlan);
        refusal.Message.ShouldBe("The plan of the organization 'acme' doesn't include federated machines (FederatedMachines) any more, and its existing machines worked until 2027-05-10 00:00 UTC.");
    }

    // An outage of the documents stops nobody, and is over soon after it ended.
    [Fact]
    public async Task AnOutage_LeavesTheLastKnownPlan_AndIsLoggedOnce()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialBusiness")), Start);
        var plans = Plans();
        await plans.GetAsync(Org, Cancellation);

        _source.DocumentFailure = new InvalidOperationException("request 1");
        _time.Advance(OrganizationPlans.CacheExpiration);
        var during = await plans.GetAsync(Org, Cancellation);
        (during.State, during.Name).ShouldBe((PlanState.LastKnown, "CommercialBusiness"));
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Byok, Cancellation);
        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Certificate, Cancellation);

        _source.DocumentFailure = new InvalidOperationException("request 2");
        _time.Advance(OrganizationPlans.FailureCacheExpiration);
        await plans.GetAsync(Org, Cancellation);
        _log.Entries.Count(entry => entry.Level == LogLevel.Error).ShouldBe(2, "one for each document, not one for each read");

        _source.DocumentFailure = null;
        _time.Advance(OrganizationPlans.FailureCacheExpiration);
        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Current);
        _log.Entries.Count(entry => entry.Level == LogLevel.Information).ShouldBe(2);
    }

    // The client of the store retries for longer than a failure is kept, so the failure counts from the end of the read.
    [Fact]
    public async Task AReadThatFailsSlowly_IsNotRepeatedAtOnce()
    {
        _source.DocumentFailure = new InvalidOperationException("down");
        _source.OnDefinitionsRead = () => _time.Advance(OrganizationPlans.FailureCacheExpiration * 1.2);
        var plans = Plans();

        await plans.GetAsync(Org, Cancellation);
        var reads = _source.Reads;
        await plans.GetAsync(Org, Cancellation);
        _source.Reads.ShouldBe(reads);

        _time.Advance(OrganizationPlans.FailureCacheExpiration);
        await plans.GetAsync(Org, Cancellation);
        _source.Reads.ShouldBeGreaterThan(reads);
    }

    // The definitions failed for another organization just before, so that failure ends while this one still reads.
    [Fact]
    public async Task AReadThatFailsSlowly_AfterTheDefinitionsFailedForAnother_IsNotRepeatedAtOnce()
    {
        const string other = "umbrella";
        _source.Organizations[other] = new OrganizationPlanFacts(OrganizationTypes.Commercial) { ETag = "0" };
        _source.DocumentFailure = new InvalidOperationException("down");
        var plans = Plans();
        await plans.GetAsync(Org, Cancellation);
        var definitionReads = _source.DefinitionReads;

        _source.OnSubscriptionRead = () => _time.Advance(OrganizationPlans.FailureCacheExpiration * 1.2);
        await plans.GetAsync(other, Cancellation);
        _source.DefinitionReads.ShouldBe(definitionReads);
        var reads = _source.Reads;
        await plans.GetAsync(other, Cancellation);

        _source.Reads.ShouldBe(reads);
    }

    // The access points and the documents are in two containers, so one can be out of reach alone.
    [Fact]
    public async Task AnOrganizationThatCantBeRead_KeepsItsPlan()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialBusiness")), Start);
        var plans = Plans();
        await plans.GetAsync(Org, Cancellation);
        var saves = _source.Saves;

        _source.OrganizationFailure = new InvalidOperationException("down");
        _time.Advance(OrganizationPlans.CacheExpiration);
        var during = await plans.GetAsync(Org, Cancellation);
        (during.State, during.Name).ShouldBe((PlanState.Current, "CommercialBusiness"));
        await plans.EnsureIncludedAsync(Org, KeyValueProtection.Byok, Cancellation);

        // Nothing is written on an organization that wasn't read, so a machine that depends on the record waits.
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("CommercialStarter")), Start);
        _time.Advance(OrganizationPlans.FailureCacheExpiration);
        (await Should.ThrowAsync<ConflictException>(() => plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation).AsTask()))
            .ErrorCode.ShouldBe(ErrorCodes.Conflict);
        _source.Saves.ShouldBe(saves);

        _source.OrganizationFailure = null;
        await plans.EnsureIncludedAsync(Org, MachineCredentialKind.Federated, Cancellation);
        _source.Saves.ShouldBe(saves + 1);
    }

    // The same outage at the first read of an instance, and then again: the stand-in isn't taken for what was known.
    [Fact]
    public async Task AnOrganizationThatWasNeverRead_IsUnknown()
    {
        _source.Organizations[Org] = new OrganizationPlanFacts(OrganizationTypes.Personal) { ETag = "0" };
        _source.OrganizationFailure = new InvalidOperationException("down");
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Unknown);
        _time.Advance(OrganizationPlans.FailureCacheExpiration);
        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Unknown);
    }

    [Fact]
    public async Task AnUnknownOrganizationOrStore_StopsNoExistingMachine()
    {
        _source.Failure = new InvalidOperationException("down");
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Unknown);
        await plans.EnsureMachineWorksAsync(Org, MachineCredentialKind.Certificate, Cancellation);
        (await Should.ThrowAsync<ConflictException>(() => plans.EnsureIncludedAsync(Org, MachineCredentialKind.Certificate, Cancellation).AsTask()))
            .ErrorCode.ShouldBe(ErrorCodes.FeatureNotInPlan);
        _source.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task APlanWithoutADefinition_IsAnErrorOfTheOperator()
    {
        _source.Subscriptions[Org] = new PlanDocument(Read(SubscriptionText("Enterprise")), Start);
        var plans = Plans();

        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Unknown);

        _log.Entries.ShouldHaveSingleItem().Message.ShouldBe("Plans: the plan 'Enterprise' of the organization 'acme' has no definition. The last known plan decides, and an organization without one keeps what it has.");
    }

    [Fact]
    public async Task ACancelledRead_IsNoOutage()
    {
        var plans = Plans();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => plans.GetAsync(Org, cancelled.Token).AsTask());

        _log.Entries.ShouldBeEmpty();
        (await plans.GetAsync(Org, Cancellation)).State.ShouldBe(PlanState.Current);
    }

    [Fact]
    public void Registration_TakesTheSection_AndStopsTheStartOnAMistake()
    {
        using var valid = Services(new() { ["Plans:Enabled"] = "true", ["Plans:IntroducedAt"] = "2027-02-01T00:00:00Z", ["Plans:GraceDays"] = "30" });
        using var invalid = Services(new() { ["Plans:Enabled"] = "true" });
        using var none = new ServiceCollection().TryAddOrganizationPlans().BuildServiceProvider();

        valid.GetRequiredService<IOrganizationPlans>().ShouldBeOfType<OrganizationPlans>();
        valid.GetRequiredService<IOptions<PlanOptions>>().Value.GraceDays.ShouldBe(30);
        Should.Throw<OptionsValidationException>(() => invalid.GetRequiredService<IOrganizationPlans>()).Message.ShouldContain("Plans:IntroducedAt");
        none.GetRequiredService<IOrganizationPlans>().ShouldBeSameAs(UnlimitedOrganizationPlans.Instance);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static ServiceProvider Services(Dictionary<string, string?> settings)
    {
        // The default registration comes first or last: the plans of the storage win.
        return new ServiceCollection()
            .AddLogging()
            .TryAddOrganizationPlans()
            .AddSingleton<IOrganizationPlanSource>(new FakeSource())
            .AddOrganizationPlans(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .TryAddOrganizationPlans()
            .BuildServiceProvider();
    }

    private OrganizationPlans Plans(Action<PlanOptions>? configure = null)
    {
        var options = new PlanOptions { Enabled = true, IntroducedAt = "2027-02-01T00:00:00Z" };
        configure?.Invoke(options);
        return new OrganizationPlans(_source, Options.Create(options), _time, _log);
    }

    private sealed class FakeSource : IOrganizationPlanSource
    {
        private int _version;

        public string DefinitionsText { get; set; } = Definitions;

        public Dictionary<string, PlanDocument> Subscriptions { get; } = [];

        public Dictionary<string, OrganizationPlanFacts?> Organizations { get; } = new() { [Org] = new OrganizationPlanFacts(OrganizationTypes.Commercial) { ETag = "0" } };

        // Of every read, and of the two documents only.
        public Exception? Failure { get; set; }

        public Exception? DocumentFailure { get; set; }

        public Exception? OrganizationFailure { get; set; }

        public Exception? SaveFailure { get; set; }

        public Action? OnDefinitionsRead { get; set; }

        public Action? OnSubscriptionRead { get; set; }

        public int RefusedSaves { get; set; }

        public int Reads { get; private set; }

        public int DefinitionReads { get; private set; }

        public int Saves { get; private set; }

        public async Task<PlanDocument?> ReadDefinitionsAsync(CancellationToken cancellationToken = default)
        {
            DefinitionReads++;
            OnDefinitionsRead?.Invoke();
            await ReadAsync(DocumentFailure, cancellationToken);
            return new PlanDocument(Read(DefinitionsText), Start);
        }

        public async Task<PlanDocument?> ReadSubscriptionAsync(string organization, CancellationToken cancellationToken = default)
        {
            OnSubscriptionRead?.Invoke();
            await ReadAsync(DocumentFailure, cancellationToken);
            return Subscriptions.GetValueOrDefault(organization);
        }

        public async Task<OrganizationPlanFacts?> ReadOrganizationAsync(string organization, CancellationToken cancellationToken = default)
        {
            await ReadAsync(OrganizationFailure, cancellationToken);
            return Organizations.GetValueOrDefault(organization);
        }

        public Task<bool> TrySaveRecordAsync(string organization, OrganizationPlanFacts facts, OrganizationPlanRecord record, CancellationToken cancellationToken = default)
        {
            Saves++;

            if (SaveFailure is not null)
            {
                return Task.FromException<bool>(SaveFailure);
            }

            if (Saves <= RefusedSaves || facts.ETag != Organizations[organization]!.ETag)
            {
                return Task.FromResult(false);
            }

            Organizations[organization] = facts with { Record = record, ETag = $"{++_version}" };
            return Task.FromResult(true);
        }

        private Task ReadAsync(Exception? failure, CancellationToken cancellationToken)
        {
            Reads++;
            cancellationToken.ThrowIfCancellationRequested();
            return (Failure ?? failure) is { } exception ? Task.FromException(exception) : Task.CompletedTask;
        }
    }
}
