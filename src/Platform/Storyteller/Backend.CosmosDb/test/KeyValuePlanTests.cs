#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// A secret level that the plan of the organization stopped including (424-458): nothing new of it, and what exists can be
// read and updated without an end.
public sealed class KeyValuePlanTests : BaseTestsClass
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;

    private static readonly KeyValueCaller Admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));
    private static readonly KeyValueReadOptions Reveal = new() { Reveal = true };
    private static readonly KeyValuePolicyUpdate AllowHsm = new() { AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm] };

    private readonly FakePlans _plans = new();
    private readonly CosmosKeyValueService _keyValues;
    private readonly CosmosKeyValuePolicyService _policies;

    public KeyValuePlanTests(Startup startup)
        : base(startup)
    {
        _keyValues = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, _plans);
        _policies = ActivatorUtilities.CreateInstance<CosmosKeyValuePolicyService>(Context.Services, _plans);
    }

    [Fact]
    public async Task AnExistingSecret_CanBeReadAndUpdated()
    {
        var project = await CreateProjectWithSecretAsync("existing");
        _plans.Missing.Add(PlatformFeatures.Hsm);

        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-1");
        await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Value = "s3cret-2" }, Admin);
        await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "s3cret-3" }, Admin);
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-3");
        (await _keyValues.GetVersionAsync(Org, project, View, "api.key", 1, reveal: true, Admin))!.Value.Should().Be("s3cret-1");

        // A delete can be undone: the pair is the same one.
        await _keyValues.DeleteAsync(Org, project, View, "api.key", new KeyValueDeleteOptions(), Admin);
        var restored = await _keyValues.RestoreAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["api.key"] }, Admin);
        restored.Items.Should().ContainSingle().Which.ErrorCode.Should().BeNull();

        _plans.Asked.Should().BeEmpty("nothing of this is new");
    }

    [Fact]
    public async Task ANewSecret_IsRefused()
    {
        var project = await CreateProjectWithSecretAsync("new");
        await _keyValues.SetAsync(Org, project, View, "other.key", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        await _keyValues.SetAsync(Org, project, View, "deleted.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "old" }, Admin);
        await _keyValues.DeleteAsync(Org, project, View, "deleted.key", new KeyValueDeleteOptions(), Admin);
        _plans.Missing.Add(PlatformFeatures.Hsm);

        await ShouldNotBeInPlanAsync(() => _keyValues.SetAsync(Org, project, View, "new.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "new" }, Admin));
        await ShouldNotBeInPlanAsync(() => _keyValues.SetAsync(Org, project, View, "other.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "moved" }, Admin));
        await ShouldNotBeInPlanAsync(() => _keyValues.SetAsync(Org, project, View, "deleted.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "again" }, Admin));
        await ShouldNotBeInPlanAsync(() => _keyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["other.key"], Protection = KeyValueProtection.Hsm }, Admin));

        (await _keyValues.GetAsync(Org, project, View, "other.key", Reveal, Admin))!.Value.Should().Be("standard");

        // Out of the level always works.
        var moved = await _keyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["api.key"], Protection = KeyValueProtection.Standard }, Admin);
        moved.Items.Should().ContainSingle().Which.ErrorCode.Should().BeNull();
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Protection.Should().Be(KeyValueProtection.Standard);
    }

    // The plan before the settings of the project, for a level that neither of them allows.
    [Fact]
    public async Task ALevelThatTheProjectDoesNotAllowEither_IsNotInThePlan()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("plan-order");
        var write = new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "new" };
        _plans.Missing.Add(PlatformFeatures.Hsm);
        await ShouldNotBeInPlanAsync(() => _keyValues.SetAsync(Org, project, View, "new.key", write, Admin));

        _plans.Missing.Clear();
        var set = () => _keyValues.SetAsync(Org, project, View, "new.key", write, Admin);
        (await set.Should().ThrowAsync<StorytellerException>()).Which.ErrorCode.Should().NotBe(ErrorCodes.FeatureNotInPlan);
    }

    [Fact]
    public async Task AnImport_NamesItsNewSecretsOnly_AndAsksOncePerLevel()
    {
        var project = await CreateProjectWithSecretAsync("import");
        await _keyValues.SetAsync(Org, project, View, "other.key", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        _plans.Missing.Add(PlatformFeatures.Hsm);
        var document = new KeyValueDocument
        {
            Items =
            [
                new KeyValueDocumentItem { Key = "plain", Protection = KeyValueProtection.Public, Value = "1" },
                new KeyValueDocumentItem { Key = "api.key", Protection = KeyValueProtection.Hsm, Value = "s3cret-2" },
                new KeyValueDocumentItem { Key = "other.key", Protection = KeyValueProtection.Hsm, Value = "moved" },
                new KeyValueDocumentItem { Key = "new.key", Protection = KeyValueProtection.Hsm, Value = "new" },
                new KeyValueDocumentItem { Key = "new.key2", Protection = KeyValueProtection.Hsm, Value = "new" },
            ],
        };

        foreach (var isDryRun in new[] { true, false })
        {
            _plans.Asked.Clear();
            var import = () => _keyValues.ImportAsync(Org, project, View, document, new KeyValueImportOptions { DryRun = isDryRun }, Admin);

            (await import.Should().ThrowAsync<KeyValueImportInvalidException>()).Which.Items.Select(item => (item.Key, item.ErrorCode)).Should().BeEquivalentTo(
            [
                ("other.key", ErrorCodes.FeatureNotInPlan),
                ("new.key", ErrorCodes.FeatureNotInPlan),
                ("new.key2", ErrorCodes.FeatureNotInPlan),
            ]);
            _plans.Asked.Count(feature => feature == PlatformFeatures.Hsm).Should().Be(1);
        }

        (await _keyValues.GetAsync(Org, project, View, "plain", Reveal, Admin)).Should().BeNull("an import with a refused item writes nothing");
    }

    // A level that a project enabled stays in its list, which the clients send with every change.
    [Fact]
    public async Task ThePolicy_CannotEnableTheLevel_AndKeepsIt()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("plan-policy");
        _plans.Missing.Add(PlatformFeatures.Hsm);
        await ShouldNotBeInPlanAsync(() => _policies.UpdateAsync(Org, project, AllowHsm, Admin));

        _plans.Missing.Clear();
        await _policies.UpdateAsync(Org, project, AllowHsm, Admin);
        _plans.Missing.Add(PlatformFeatures.Hsm);

        var updated = await _policies.UpdateAsync(Org, project, AllowHsm with { DefaultSecretProtection = KeyValueProtection.Hsm }, Admin);
        updated.AllowedProtections.Should().Contain(KeyValueProtection.Hsm);
        (await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin)).Should().NotBeNull("the key of existing secrets still rotates");
    }

    private static async Task ShouldNotBeInPlanAsync(Func<Task> action)
    {
        (await action.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.FeatureNotInPlan);
    }

    // A project that allows Hsm, with one such secret at version 1.
    private async Task<string> CreateProjectWithSecretAsync(string name)
    {
        var project = await Context.CreateProjectWithAccessPointAsync($"plan-{name}");
        await _policies.UpdateAsync(Org, project, AllowHsm, Admin);
        await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "s3cret-1" }, Admin);
        _plans.Asked.Clear();
        return project;
    }

    private sealed class FakePlans : IOrganizationPlans
    {
        public HashSet<string> Missing { get; } = [];

        // The features asked for something new.
        public List<string> Asked { get; } = [];

        public ValueTask<OrganizationPlan> GetAsync(string organization, CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(new OrganizationPlan(
                organization,
                PlanState.Current,
                DateTimeOffset.UtcNow,
                PlatformFeatures.DecidedByPlan.Select(feature => new PlanFeature(feature, IsIncluded: !Missing.Contains(feature)))));
        }

        public ValueTask<OrganizationPlan> GetForNewAsync(string organization, string feature, CancellationToken cancellationToken = default)
        {
            Asked.Add(feature);
            return GetAsync(organization, cancellationToken);
        }
    }
}
