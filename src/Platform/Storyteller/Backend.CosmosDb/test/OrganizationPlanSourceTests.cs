#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Features;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The documents of the plans as the platform stores them (424-458): the definitions and the plan of an organization are
// configurations of the operator's project, and the last known plan is kept on the organization itself. Every test has a
// project of the operator and an organization of its own.
public class OrganizationPlanSourceTests(Startup startup)
    : BaseTestsClass(startup)
{
    private readonly string _project = $"plans-{Guid.NewGuid().ToString("N")[..8]}";
    private readonly string _organization = $"p-{Guid.NewGuid():N}"[..14];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    private PlanOptions PlanOptions => new() { Enabled = true, IntroducedAt = "2026-01-01T00:00:00Z", Project = $"{TestConstants.Organization}.{_project}" };

    private CosmosOrganizationPlanSource Source => new(
        Repositories,
        Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
        Options.Create(PlanOptions));

    [Fact]
    public async Task WithoutDocuments_ThereIsNothing()
    {
        (await Source.ReadDefinitionsAsync(Cancellation)).Should().BeNull();
        (await Source.ReadSubscriptionAsync(_organization, Cancellation)).Should().BeNull();
        (await Source.ReadOrganizationAsync(_organization, Cancellation)).Should().BeNull();
    }

    // The own content only: what the usage inherits from rst.storyteller, the definitions, is not a part of its plan.
    [Fact]
    public async Task TheDocuments_AreTheOwnContentWithTheTimeOfItsLastSave()
    {
        var before = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SaveAsync(AnnotationKey.CreateResponsibility("storyteller"), """{ "Plans": { "CommercialStarter": { "Title": "Starter", "OrganizationType": "Commercial", "Features": { "FederatedMachines": "Included" } } } }""");
        await SaveAsync(Subscription, """{ "Subscription": { "Plan": "CommercialStarter", "ExpiresAt": "2030-01-01T00:00:00Z", "AddOns": { "Hsm": {} } } }""");

        var definitions = (await Source.ReadDefinitionsAsync(Cancellation))!;
        var subscription = (await Source.ReadSubscriptionAsync(_organization, Cancellation))!;

        definitions.ModifiedAt.Should().BeAfter(before);
        PlanCatalog.Parse(definitions.Content, definitions.ModifiedAt).Find("CommercialStarter")!.Title.Should().Be("Starter");
        subscription.Content.TryGetProperty("Plans", out _).Should().BeFalse();
        var parsed = PlanSubscription.Parse(subscription.Content, subscription.ModifiedAt);
        (parsed.Plan, parsed.ExpiresAt).Should().Be(("CommercialStarter", new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        parsed.AddOns.Should().ContainKey(PlatformFeatures.Hsm);
    }

    // Its configuration waits for the end of the retention, but the plan ended with the annotation.
    [Fact]
    public async Task ADeletedUsage_HasNoPlan()
    {
        await SaveAsync(Subscription, """{ "Subscription": { "Plan": "CommercialStarter" } }""");

        await Annotations.DeleteAnnotationAsync(Key(Subscription));

        (await Source.ReadSubscriptionAsync(_organization, Cancellation)).Should().BeNull();
    }

    [Fact]
    public async Task TheRecord_ComesBackAsItWasSaved_AndLeavesTheRestOfTheOrganization()
    {
        await CreateOrganizationAsync(new AccessPointEntity
        {
            Key = _organization,
            AccessMap = new() { ["ada"] = AccountRole.Owner },
            Type = OrganizationTypes.Personal,
            CreatedAt = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
        });
        var record = new OrganizationPlanRecord
        {
            Plan = "PersonalPlus",
            Features = [PlatformFeatures.FederatedMachines, PlatformFeatures.Byok],
            ExpiresAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Byok] = new(2027, 5, 1, 0, 0, 0, TimeSpan.Zero) },
            EndedAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Certificates] = new(2026, 12, 20, 10, 30, 15, 123, TimeSpan.Zero) },
            SeenAt = new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero),
        };
        var facts = (await Source.ReadOrganizationAsync(_organization, Cancellation))!;
        (facts.Type, facts.CreatedAt, facts.TypeChangedAt, facts.Record).Should().Be((OrganizationTypes.Personal, new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), null, null));

        (await Source.TrySaveRecordAsync(_organization, facts, record, Cancellation)).Should().BeTrue();

        var saved = (await Source.ReadOrganizationAsync(_organization, Cancellation))!;
        saved.Record.Should().BeEquivalentTo(record);
        saved.Record!.SaysTheSameAs(record).Should().BeTrue();
        saved.ETag.Should().NotBe(facts.ETag);

        // The access service, which reads with the other serializer, still finds the members and the type.
        var point = await Context.Services.GetRequiredService<IAccessService>().GetAccessPointAsync(_organization);
        point!.Type.Should().Be(OrganizationTypes.Personal);
        point.AccessMap.Should().BeEquivalentTo(new Dictionary<string, AccountRole> { ["ada"] = AccountRole.Owner });

        // Read by somebody else before that save: the caller reads the organization again.
        (await Source.TrySaveRecordAsync(_organization, facts, record with { Plan = "PersonalFree" }, Cancellation)).Should().BeFalse();
        (await Source.ReadOrganizationAsync(_organization, Cancellation))!.Record!.Plan.Should().Be("PersonalPlus");
    }

    // A change of the members rewrites the access point; the plan must survive it.
    [Fact]
    public async Task TheRecord_SurvivesAWriteOfTheAccessService()
    {
        var access = Context.Services.GetRequiredService<IAccessService>();
        var member = $"{_organization}-member";
        await access.CreateAccountAsync(
            new AccountCreate { IdentityId = member, UserName = $"{member}@example.com", Name = member },
            AccessCaller.Account(member));
        await CreateOrganizationAsync(new AccessPointEntity { Key = _organization, AccessMap = new() { ["ada"] = AccountRole.Owner, [member] = AccountRole.Reader } });
        var facts = (await Source.ReadOrganizationAsync(_organization, Cancellation))!;
        facts.Type.Should().Be(OrganizationTypes.Commercial, "an organization from before the types is commercial");
        await Source.TrySaveRecordAsync(_organization, facts, new OrganizationPlanRecord { Plan = "CommercialFree" }, Cancellation);

        await access.SetMemberRoleAsync(_organization, member, AccountRole.Contributor, AccessCaller.Account("ada"));

        (await access.GetAccessPointAsync(_organization))!.AccessMap[member].Should().Be(AccountRole.Contributor);
        (await Source.ReadOrganizationAsync(_organization, Cancellation))!.Record!.Plan.Should().Be("CommercialFree");
    }

    // The whole way: assigned, read, recorded, and taken away again.
    [Fact]
    public async Task ThePlans_FollowTheDocuments()
    {
        await CreateOrganizationAsync(new AccessPointEntity { Key = _organization, AccessMap = new(), CreatedAt = DateTimeOffset.UtcNow.AddDays(-1) });
        await SaveAsync(AnnotationKey.CreateResponsibility("storyteller"), """{ "Plans": { "CommercialStarter": { "Title": "Starter", "OrganizationType": "Commercial", "Features": { "FederatedMachines": "Included" } } } }""");
        await SaveAsync(Subscription, """{ "Subscription": { "Plan": "CommercialStarter" } }""");

        var plan = await Plans().GetForNewAsync(_organization, PlatformFeatures.FederatedMachines, Cancellation);

        (plan.State, plan.Name, plan.Includes(PlatformFeatures.FederatedMachines)).Should().Be((PlanState.Current, "CommercialStarter", true));
        (await Source.ReadOrganizationAsync(_organization, Cancellation))!.Record!.Features.Should().Equal(PlatformFeatures.FederatedMachines);

        // A write merges into the stored document, so the member is removed by name.
        await Configurations.CreateOrUpdateConfigurationAsync(Key(Subscription), JObject.Parse("""{ "$remove": ["Subscription"] }"""), AuditActor.System);
        var ended = (await Plans().GetAsync(_organization, Cancellation)).Find(PlatformFeatures.FederatedMachines)!;

        ended.IsIncluded.Should().BeFalse();
        ended.WorksUntil.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(60), TimeSpan.FromMinutes(5));
    }

    private AnnotationKey Subscription => AnnotationKey.CreateUsage(_organization, "storyteller");

    // Without anything cached.
    private OrganizationPlans Plans() => new(Source, Options.Create(PlanOptions), TimeProvider.System, NullLogger<OrganizationPlans>.Instance);

    private FullKey Key(AnnotationKey annotation) => FullKey.Create(annotation, TestConstants.Organization, _project, Constants.DefaultViewName);

    private async Task SaveAsync(AnnotationKey annotation, string content)
    {
        await Annotations.CreateAnnotationsFromStringAsync(TestConstants.Organization, _project, Constants.DefaultViewName, [annotation.ToString()], AuditActor.System);
        await Configurations.CreateOrUpdateConfigurationAsync(Key(annotation), JObject.Parse(content), AuditActor.System);
    }

    private Task CreateOrganizationAsync(AccessPointEntity entity)
    {
        return Repositories.GetCore().Container.CreateItemAsync(entity, new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
    }
}
