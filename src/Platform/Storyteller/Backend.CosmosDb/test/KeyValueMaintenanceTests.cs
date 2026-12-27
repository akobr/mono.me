#nullable enable

using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Audit;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// Rotation of a key-encryption key, the re-wrap of the stored envelopes, and the change of a key's level.
public class KeyValueMaintenanceTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;

    private static readonly KeyValueCaller Admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));

    private IKeyValueService KeyValues => Context.Services.GetRequiredService<IKeyValueService>();

    private IKeyValuePolicyService Policies => Context.Services.GetRequiredService<IKeyValuePolicyService>();

    private IKeyValueMaintenanceService Maintenance => Context.Services.GetRequiredService<IKeyValueMaintenanceService>();

    private FakeKeyEncryptionProvider Standard => Context.Services.GetRequiredService<FakeKeyEncryptionProvider>();

    [Fact]
    public async Task Rotate_StartsARewrapThatMovesEveryEnvelopeAndKeepsTheTtl()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("rotate");
        await KeyValues.SetAsync(Org, project, View, "a", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "a1" }, Admin);
        await KeyValues.SetAsync(Org, project, View, "a", new KeyValueWrite { Value = "a2" }, Admin);
        await KeyValues.SetAsync(Org, project, View, "b", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "b1" }, Admin);
        await KeyValues.SetAsync(Org, project, View, "b", new KeyValueWrite { Value = "b2" }, Admin);
        await KeyValues.DeleteAsync(Org, project, View, "b", new KeyValueDeleteOptions(), Admin);
        await KeyValues.SetAsync(Org, project, "rollout", "c", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "c1" }, Admin);
        await KeyValues.SetAsync(Org, project, View, "p", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "public" }, Admin);
        var versionBefore = Standard.CurrentVersion;
        var deletedBefore = await KeyValues.GetAsync(Org, project, View, "b", new KeyValueReadOptions { IncludeDeleted = true }, Admin);

        var rotated = await Policies.RotateAsync(Org, project, KeyValueProtection.Standard, Admin);

        rotated.Standard!.CurrentKeyVersion.Should().NotBe(versionBefore);
        rotated.Rewrap.Should().NotBeNull();
        rotated.Rewrap!.CompletedAt.Should().BeNull();
        rotated.Rewrap.TargetKeyVersion.Should().Be(Standard.CurrentVersion);

        var status = await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);

        status!.Processed.Should().Be(6, "a (catalog and 1 history item), b (deleted catalog and 2 history items) and c in the other view");
        status.CompletedAt.Should().NotBeNull();
        status.LastError.Should().BeNull();

        // every stored value still decrypts, under the new key version
        (await KeyValues.GetAsync(Org, project, View, "a", new KeyValueReadOptions { Reveal = true }, Admin))!.Value.Should().Be("a2");
        (await KeyValues.GetVersionAsync(Org, project, View, "a", 1, reveal: true, Admin))!.Value.Should().Be("a1");
        (await KeyValues.GetAsync(Org, project, "rollout", "c", new KeyValueReadOptions { Reveal = true }, Admin))!.Value.Should().Be("c1");
        var deletedAfter = await KeyValues.GetAsync(Org, project, View, "b", new KeyValueReadOptions { IncludeDeleted = true, Reveal = true }, Admin);
        deletedAfter!.Value.Should().Be("b2");
        deletedAfter.ExpiresAt.Should().BeCloseTo(deletedBefore!.ExpiresAt!.Value, TimeSpan.FromSeconds(5), "the re-wrap keeps the ttl");

        var again = await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);
        again!.Processed.Should().Be(0, "a run after the completed one is a new status with nothing to do");
        again.CompletedAt.Should().NotBeNull();

        var policy = await Context.Services.GetRequiredService<IKeyValuePolicyStore>().GetAsync(Org, project);
        policy.Rewrap!.CompletedAt.Should().NotBeNull();

        var events = await Context.Services.GetRequiredService<IKeyValueAuditLog>().QueryAsync(Org, project, new KeyValueAuditQuery());
        events.Items.Select(entry => entry.Operation).Should().Contain([KeyValueAuditOperation.Rotate, KeyValueAuditOperation.Rewrap]);
    }

    [Fact]
    public async Task DailyCheck_NoticesANewKeyVersion()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("check");
        await KeyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "v" }, Admin);

        var first = await Maintenance.CheckKeysAsync(Org, project, force: true);
        first.Standard.Should().NotBeNull("the free Standard key is made sure of");
        first.Rewrap.Should().BeNull();

        await Standard.RotateAsync(await Context.Services.GetRequiredService<IKeyValuePolicyStore>().GetScopeAsync(Org, project), first);
        var second = await Maintenance.CheckKeysAsync(Org, project, force: true);

        second.Standard!.CurrentKeyVersion.Should().Be(Standard.CurrentVersion);
        second.Rewrap.Should().NotBeNull();
        second.Rewrap!.Protection.Should().Be(KeyValueProtection.Standard);

        await Maintenance.RunAsync();
        var afterRun = await Context.Services.GetRequiredService<IKeyValuePolicyStore>().GetAsync(Org, project);
        afterRun.Rewrap!.CompletedAt.Should().NotBeNull();
        (await KeyValues.GetAsync(Org, project, View, "s", new KeyValueReadOptions { Reveal = true }, Admin))!.Value.Should().Be("v");
    }

    // 424-167: a Standard key the policy does not know is recorded at the next run, whenever the other keys were checked.
    [Fact]
    public async Task DailyCheck_RecordsAMissingStandardKey_RightAfterAnotherCheck()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("missing");
        var allowHsm = new KeyValuePolicyUpdate { AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm] };
        var enabled = await Policies.UpdateAsync(Org, project, allowHsm, Admin);
        enabled.Hsm!.Key!.CheckedAt.Should().NotBeNull("enabling the level checked the HSM key just now");
        enabled.Standard.Should().BeNull();

        var checkedPolicy = await Maintenance.CheckKeysAsync(Org, project);

        checkedPolicy.Standard.Should().NotBeNull("the check does not wait 20 hours for a key it does not know");
        checkedPolicy.Standard!.CurrentKeyVersion.Should().Be(Standard.CurrentVersion);
        checkedPolicy.Version.Should().Be(enabled.Version + 1);

        var again = await Maintenance.CheckKeysAsync(Org, project);
        again.Version.Should().Be(checkedPolicy.Version, "with every key known, the check waits for its interval again");
    }

    // A re-wrap on an instance whose cache predates the first Standard secret keeps the key that secret recorded.
    [Fact]
    public async Task Rewrap_OnAStaleInstance_KeepsTheRecordedStandardKey()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("stale");
        var allowHsm = new KeyValuePolicyUpdate { AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm] };
        await Policies.UpdateAsync(Org, project, allowHsm, Admin);
        using var otherCache = new MemoryCache(new MemoryCacheOptions());
        var repositories = Context.Services.GetRequiredService<IContainerRepositoryProvider>();
        var otherStore = new CosmosKeyValuePolicyStore(repositories, Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(), otherCache);
        var otherMaintenance = new CosmosKeyValueMaintenanceService(
            otherStore,
            Context.Services.GetServices<IKeyEncryptionProvider>(),
            repositories,
            Context.Services.GetRequiredService<IOptions<KeyValueOptions>>(),
            new AppSettingsAvailability());
        (await otherStore.GetAsync(Org, project)).Standard.Should().BeNull("the other instance caches the policy before the first Standard secret");

        await KeyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "v" }, Admin);
        await otherMaintenance.RewrapAsync(Org, project, KeyValueProtection.Hsm);

        var policy = await Policies.GetAsync(Org, project);
        policy.Rewrap!.Protection.Should().Be(KeyValueProtection.Hsm);
        policy.Standard!.KeyId.Should().Be(Standard.KeyId, "the re-wrap's save never takes the key away");
    }

    // The vault rotated on its own after the pending re-wrap started: the run moves to the newest version and completes.
    [Fact]
    public async Task Rewrap_CompletesAPendingTargetOlderThanTheCurrentVersion()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("oldtarget");
        await KeyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "v" }, Admin);
        var rotated = await Policies.RotateAsync(Org, project, KeyValueProtection.Standard, Admin);
        await Standard.RotateAsync(await Context.Services.GetRequiredService<IKeyValuePolicyStore>().GetScopeAsync(Org, project), rotated);

        var status = await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);

        status!.TargetKeyVersion.Should().Be(Standard.CurrentVersion);
        status.TargetKeyVersion.Should().NotBe(rotated.Rewrap!.TargetKeyVersion);
        var stored = (await Policies.GetAsync(Org, project)).Rewrap!;
        stored.TargetKeyVersion.Should().Be(Standard.CurrentVersion);
        stored.CompletedAt.Should().NotBeNull("the older target is not a newer re-wrap");
    }

    // A rotation while a re-wrap runs starts a re-wrap of its own; the running one does not mark it complete.
    [Fact]
    public async Task Rewrap_KeepsTheReWrapOfARotationDuringTheRun()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("midrotate");
        await KeyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "v" }, Admin);
        var first = await Policies.RotateAsync(Org, project, KeyValueProtection.Standard, Admin);
        string? secondTarget = null;
        Standard.BeforeUnwrap = async () =>
        {
            Standard.BeforeUnwrap = null;
            secondTarget = (await Policies.RotateAsync(Org, project, KeyValueProtection.Standard, Admin)).Rewrap!.TargetKeyVersion;
        };

        try
        {
            var status = await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);
            status!.TargetKeyVersion.Should().Be(first.Rewrap!.TargetKeyVersion);
        }
        finally
        {
            Standard.BeforeUnwrap = null;
        }

        var policy = await Policies.GetAsync(Org, project);
        secondTarget.Should().NotBe(first.Rewrap.TargetKeyVersion);
        policy.Rewrap!.TargetKeyVersion.Should().Be(secondTarget);
        policy.Rewrap.CompletedAt.Should().BeNull("the second rotation's re-wrap is still to do");

        await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);
        (await Policies.GetAsync(Org, project)).Rewrap!.CompletedAt.Should().NotBeNull();
        (await KeyValues.GetAsync(Org, project, View, "s", new KeyValueReadOptions { Reveal = true }, Admin))!.Value.Should().Be("v");
    }

    [Fact]
    public async Task Protect_MovesAKeyBetweenTheServerSideLevels()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("protect");
        await Policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate
        {
            AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm],
        }, Admin);
        await KeyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "v" }, Admin);
        await KeyValues.SetAsync(Org, project, View, "p", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "x" }, Admin);

        var result = await KeyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { KeyPrefix = string.Empty, Keys = ["s", "p"], Protection = KeyValueProtection.Hsm }, Admin);

        result.Items.Select(item => (item.Key, item.Outcome)).Should().Equal(("s", KeyValueBulkOutcome.Done), ("p", KeyValueBulkOutcome.NotAllowed));
        result.Items[0].Version.Should().Be(2);

        var current = await KeyValues.GetAsync(Org, project, View, "s", new KeyValueReadOptions { Reveal = true }, Admin);
        current!.Protection.Should().Be(KeyValueProtection.Hsm);
        current.Value.Should().Be("v");
        var versions = await KeyValues.GetVersionsAsync(Org, project, View, "s");
        versions.Select(version => version.Protection).Should().Equal(KeyValueProtection.Standard, KeyValueProtection.Hsm);
        (await KeyValues.GetVersionAsync(Org, project, View, "s", 1, reveal: true, Admin))!.Value.Should().Be("v", "the old version keeps its level and still decrypts");

        var byPrefix = await KeyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { KeyPrefix = "s", Protection = KeyValueProtection.Standard }, Admin);
        byPrefix.Items.Single().Outcome.Should().Be(KeyValueBulkOutcome.Done);

        var notAllowed = () => KeyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["s"], Protection = KeyValueProtection.Byok }, Admin);
        (await notAllowed.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.ProtectionNotAllowed);

        var reader = await KeyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["s"], Protection = KeyValueProtection.Hsm }, KeyValueCaller.WithoutSecrets(AuditActor.Account("reader")));
        reader.Items.Single().Outcome.Should().Be(KeyValueBulkOutcome.Forbidden);
    }
}
