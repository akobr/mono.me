#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// A secret level that the deployment turns off while the API runs (424-458): no value of it is read or written, everything
// else about its pairs works, and nothing is lost once it is on again.
public sealed class KeyValueAvailabilityTests : BaseTestsClass, IDisposable
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;

    private static readonly KeyValueCaller Admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));
    private static readonly KeyValueReadOptions Reveal = new() { Reveal = true };

    private readonly SwitchableAvailability _availability = new();
    private readonly EnvelopeValueProtector _protector;
    private readonly CosmosKeyValueService _keyValues;
    private readonly CosmosKeyValuePolicyService _policies;
    private readonly CosmosKeyValueMaintenanceService _maintenance;

    public KeyValueAvailabilityTests(Startup startup)
        : base(startup)
    {
        var services = Context.Services;
        _protector = ActivatorUtilities.CreateInstance<EnvelopeValueProtector>(services, _availability);
        _keyValues = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(services, _availability, _protector);
        _policies = ActivatorUtilities.CreateInstance<CosmosKeyValuePolicyService>(services, _availability);
        _maintenance = ActivatorUtilities.CreateInstance<CosmosKeyValueMaintenanceService>(services, _availability);
    }

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task ALevelTurnedOff_RefusesEveryReadOfAValue_AndGivesItBack()
    {
        var project = await CreateProjectWithSecretAsync("reads");
        await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Value = "s3cret-2" }, Admin);
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-2", "the plaintext is cached from now on");

        _availability.TurnOff(KeyValueProtection.Hsm);

        await ShouldNotBeOfferedAsync(() => _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.GetVersionAsync(Org, project, View, "api.key", 1, reveal: true, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.GetVersionChangesAsync(Org, project, View, "api.key", 1, 2, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.ExportAsync(Org, project, View, new KeyValueExportRequest { IncludeSecrets = true }, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.LookupAsync(Org, project, View, "api.key", includeSecrets: true));

        _availability.TurnOff();

        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-2");
        (await _keyValues.GetVersionAsync(Org, project, View, "api.key", 1, reveal: true, Admin))!.Value.Should().Be("s3cret-1");
        (await _keyValues.LookupAsync(Org, project, View, "api.key", includeSecrets: true))!.Value.Should().Be("s3cret-2");
    }

    [Fact]
    public async Task ALevelTurnedOff_LeavesEverythingThatNeedsNoValue()
    {
        var project = await CreateProjectWithSecretAsync("rest");
        _availability.TurnOff(KeyValueProtection.Hsm);

        (await _keyValues.ListAsync(Org, project, View, new KeyValueListRequest())).Items.Select(item => item.Key).Should().Contain("api.key");
        (await _keyValues.GetAsync(Org, project, View, "api.key", new KeyValueReadOptions(), Admin))!.Value.Should().BeNull();
        (await _keyValues.GetVersionsAsync(Org, project, View, "api.key")).Should().HaveCount(1);
        (await _keyValues.LookupAsync(Org, project, View, "api.key", includeSecrets: false)).Should().BeNull();

        (await _keyValues.DeleteAsync(Org, project, View, "api.key", new KeyValueDeleteOptions(), Admin)).Should().BeTrue();
        var restored = await _keyValues.RestoreAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["api.key"] }, Admin);
        restored.Items.Should().ContainSingle().Which.ErrorCode.Should().BeNull();

        _availability.TurnOff();
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-1", "the pair survived a delete and a restore");

        _availability.TurnOff(KeyValueProtection.Hsm);
        (await _keyValues.DeleteAsync(Org, project, View, "api.key", new KeyValueDeleteOptions { Permanent = true }, Admin)).Should().BeTrue();
    }

    [Fact]
    public async Task ALevelTurnedOff_RefusesEveryWriteOfAValue()
    {
        var project = await CreateProjectWithSecretAsync("writes");
        await _keyValues.SetAsync(Org, project, View, "other.key", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        _availability.TurnOff(KeyValueProtection.Hsm);

        await ShouldNotBeOfferedAsync(() => _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Value = "s3cret-2" }, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.SetAsync(Org, project, View, "new.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "new" }, Admin));
        await ShouldNotBeOfferedAsync(() => _keyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["other.key"], Protection = KeyValueProtection.Hsm }, Admin));

        // Out of the level that is off: the value would have to be read.
        var moved = await _keyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["api.key"], Protection = KeyValueProtection.Standard }, Admin);
        moved.Items.Should().ContainSingle().Which.ErrorCode.Should().Be(ErrorCodes.FeatureNotOffered);

        // A new value at another level replaces the one that nobody can read.
        var replaced = await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "replaced" }, Admin);
        replaced.Protection.Should().Be(KeyValueProtection.Standard);
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("replaced");
        (await _keyValues.GetAsync(Org, project, View, "other.key", Reveal, Admin))!.Value.Should().Be("standard");
    }

    // Item by item, as every other problem of an import. An item without a value writes nothing, so its level doesn't matter.
    [Fact]
    public async Task Import_ALevelTurnedOff_NamesItsValuesOnly()
    {
        var project = await CreateProjectWithSecretAsync("import");
        _availability.TurnOff(KeyValueProtection.Hsm);
        var document = new KeyValueDocument
        {
            Items =
            [
                new KeyValueDocumentItem { Key = "plain", Protection = KeyValueProtection.Public, Value = "1" },
                new KeyValueDocumentItem { Key = "api.key", Protection = KeyValueProtection.Hsm },
                new KeyValueDocumentItem { Key = "new.key", Protection = KeyValueProtection.Hsm, Value = "new" },
            ],
        };

        var import = () => _keyValues.ImportAsync(Org, project, View, document, new KeyValueImportOptions { DryRun = true }, Admin);

        (await import.Should().ThrowAsync<KeyValueImportInvalidException>()).Which.Items.Select(item => (item.Key, item.ErrorCode)).Should().Equal(("new.key", ErrorCodes.FeatureNotOffered));

        var allowed = document with { Items = document.Items.Where(item => item.Key != "new.key").ToList() };
        var plan = await _keyValues.ImportAsync(Org, project, View, allowed, new KeyValueImportOptions { DryRun = true }, Admin);

        plan.Items.Select(item => (item.Key, item.Action, item.ErrorCode)).Should().BeEquivalentTo(
        [
            ("plain", KeyValueImportAction.Create, (string?)null),
            ("api.key", KeyValueImportAction.Unchanged, null),
        ]);
    }

    [Fact]
    public async Task ThePolicy_CannotEnableALevelThatIsTurnedOff_AndKeepsOneItHas()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("policy");
        _availability.TurnOff(KeyValueProtection.Hsm);
        var allowHsm = new KeyValuePolicyUpdate { AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm] };

        await ShouldNotBeOfferedAsync(() => _policies.UpdateAsync(Org, project, allowHsm, Admin));

        _availability.TurnOff();
        await _policies.UpdateAsync(Org, project, allowHsm, Admin);
        _availability.TurnOff(KeyValueProtection.Hsm);

        // The clients send the whole list with every change, so a level the project has may stay in it.
        var updated = await _policies.UpdateAsync(Org, project, allowHsm with { DefaultSecretProtection = KeyValueProtection.Hsm }, Admin);
        updated.AllowedProtections.Should().Contain(KeyValueProtection.Hsm);
        await ShouldNotBeOfferedAsync(() => _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin));
    }

    // Its key is left alone, and a rotation that was not finished waits until the level is back.
    [Fact]
    public async Task TheMaintenance_SkipsALevelThatIsTurnedOff()
    {
        var project = await CreateProjectWithSecretAsync("maintenance");
        await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin);
        _availability.TurnOff(KeyValueProtection.Hsm);

        (await _maintenance.RewrapAsync(Org, project, KeyValueProtection.Hsm)).Should().BeNull();
        var store = Context.Services.GetRequiredService<IKeyValuePolicyStore>();
        (await store.GetCurrentAsync(Org, project)).Rewrap!.CompletedAt.Should().BeNull("the re-wrap waits");

        _availability.TurnOff();
        (await _maintenance.RewrapAsync(Org, project, KeyValueProtection.Hsm))!.CompletedAt.Should().NotBeNull();
        (await _keyValues.GetAsync(Org, project, View, "api.key", Reveal, Admin))!.Value.Should().Be("s3cret-1");
    }

    // One re-wrap at a time, and that of the level that is off stays open: the new version of another level's key must not be
    // forgotten meanwhile.
    [Fact]
    public async Task TheMaintenance_StartsTheReWrapOfAnotherLevel_OnceTheOpenOneIsDone()
    {
        var project = await CreateProjectWithSecretAsync("maintenance-two");
        await _keyValues.SetAsync(Org, project, View, "other.key", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        var known = await _maintenance.CheckKeysAsync(Org, project, force: true);
        await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin);
        _availability.TurnOff(KeyValueProtection.Hsm);
        var standard = Context.Services.GetServices<IKeyEncryptionProvider>().OfType<FakeKeyEncryptionProvider>().Single(provider => provider.Protection == KeyValueProtection.Standard);
        await standard.RotateAsync(new KeyValueScope(Org, project, Instance: null), known);

        var waiting = await _maintenance.CheckKeysAsync(Org, project, force: true);
        waiting.Rewrap!.Protection.Should().Be(KeyValueProtection.Hsm);
        waiting.Standard!.CurrentKeyVersion.Should().Be(known.Standard!.CurrentKeyVersion, "the new version is recorded with its re-wrap");
        waiting.Standard.CheckedAt.Should().BeAfter(known.Standard.CheckedAt!.Value);

        _availability.TurnOff();
        (await _maintenance.RewrapAsync(Org, project, KeyValueProtection.Hsm))!.CompletedAt.Should().NotBeNull();
        var started = await _maintenance.CheckKeysAsync(Org, project, force: true);
        started.Standard!.CurrentKeyVersion.Should().Be(standard.CurrentVersion);
        started.Rewrap!.Protection.Should().Be(KeyValueProtection.Standard);
        started.Rewrap.CompletedAt.Should().BeNull();
    }

    private static async Task ShouldNotBeOfferedAsync(Func<Task> action)
    {
        (await action.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.FeatureNotOffered);
    }

    // A project that allows Hsm, with one such secret at version 1.
    private async Task<string> CreateProjectWithSecretAsync(string name)
    {
        var project = await Context.CreateProjectWithAccessPointAsync($"off-{name}");
        await _policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate { AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm] }, Admin);
        await _keyValues.SetAsync(Org, project, View, "api.key", new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = "s3cret-1" }, Admin);
        return project;
    }

    private sealed class SwitchableAvailability : IDeploymentAvailability
    {
        public DeploymentAvailability Current { get; private set; } = new(new MachineAuthenticationOptions());

        public void TurnOff(params KeyValueProtection[] protections) => Current = new DeploymentAvailability(new MachineAuthenticationOptions(), protections);

        public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);

        public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
    }
}
