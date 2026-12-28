using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Audit;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.KeyValues.Usage;
using _42.Platform.Storyteller.Transferring;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The writers outside a request next to deletions (spec 2026-12-06, section 6): the key/value maintenance, the buffered
// usage counts and binding reads, the usage snapshot and the view transfers never write into a deleted target, and the
// reader of deleted keys answers what the account's map needs.
public class DeletedTargetBackgroundTests(Startup startup)
    : DeletionTestsBase(startup)
{
    private IOptions<KeyValueOptions> KeyValueOptions => Context.Services.GetRequiredService<IOptions<KeyValueOptions>>();

    private IOptions<System.Text.Json.JsonSerializerOptions> SystemOptions => Context.Services.GetRequiredService<IOptions<System.Text.Json.JsonSerializerOptions>>();

    [Fact]
    public async Task MaintenanceRun_AfterAnOrganizationDelete_TouchesNoneOfItsProjects()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var (_, activeOrganization, activeKey) = await CreateOrganizationAsync();

        // the defaults allow Standard, whose key the policy does not know yet: every run would make sure of it and save
        foreach (var key in new[] { projectKey, webKey, activeKey })
        {
            var point = await ReadPointAsync(key);
            await ReplacePointAsync(point with { KeyValues = KeyValuePolicyDefaults.Create() with { Version = 1 } });
        }

        var store = new CosmosKeyValuePolicyStore(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions()));
        var mine = new[] { projectKey, webKey, activeKey };
        var listedBefore = (await store.ListAsync(TestContext.Current.CancellationToken))
            .Where(entry => mine.Contains($"{entry.Organization}.{entry.Project}"))
            .ToList();
        listedBefore.Should().HaveCount(3);

        await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        // a run that listed the projects before the delete: the checks before every key and every save stop it
        var provider = new RecordingKeyProvider();
        var maintenance = new CosmosKeyValueMaintenanceService(
            new ListedPolicyStore(store, listedBefore),
            [provider],
            Repositories,
            KeyValueOptions,
            new AppSettingsAvailability(),
            null,
            Clock,
            null,
            new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions())));

        await maintenance.RunAsync(TestContext.Current.CancellationToken);

        provider.Organizations.Should().OnlyContain(name => name == activeOrganization).And.NotBeEmpty();
        (await ReadPointAsync(projectKey)).KeyValues.Should().BeEquivalentTo(KeyValuePolicyDefaults.Create() with { Version = 1 });
        (await ReadPointAsync(webKey)).KeyValues.Should().BeEquivalentTo(KeyValuePolicyDefaults.Create() with { Version = 1 });
        var active = (await ReadPointAsync(activeKey)).KeyValues;
        active.Version.Should().Be(2);
        active.Standard.Should().NotBeNull();

        // and the list of a run that starts now leaves them out
        var listedNow = (await store.ListAsync(TestContext.Current.CancellationToken)).Select(entry => $"{entry.Organization}.{entry.Project}").ToList();
        listedNow.Should().Contain(activeKey).And.NotContain([projectKey, webKey]);
    }

    [Fact]
    public async Task MaintenanceRun_OfAProjectPurgedDuringTheRun_CreatesNoKeyUnderItsName()
    {
        var (_, organization, projectKey) = await CreateOrganizationAsync();
        var (_, activeOrganization, activeKey) = await CreateOrganizationAsync();

        // the defaults allow Standard, whose key the policy does not know yet: every run would make sure of it and save
        foreach (var key in new[] { projectKey, activeKey })
        {
            var point = await ReadPointAsync(key);
            await ReplacePointAsync(point with { KeyValues = KeyValuePolicyDefaults.Create() with { Version = 1 } });
        }

        var store = new CosmosKeyValuePolicyStore(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions()));
        var mine = new[] { projectKey, activeKey };
        var listedBefore = (await store.ListAsync(TestContext.Current.CancellationToken))
            .Where(entry => mine.Contains($"{entry.Organization}.{entry.Project}"))
            .ToList();
        listedBefore.Should().HaveCount(2);

        // after the list, the project is purged and its stub expires: no point is left, and no stamp
        await DeletePointAsync(projectKey);
        var provider = new RecordingKeyProvider();
        var maintenance = new CosmosKeyValueMaintenanceService(
            new ListedPolicyStore(new CosmosKeyValuePolicyStore(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions())), listedBefore),
            [provider],
            Repositories,
            KeyValueOptions,
            new AppSettingsAvailability(),
            null,
            Clock,
            null,
            new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions())));

        await maintenance.RunAsync(TestContext.Current.CancellationToken);

        provider.Organizations.Should().NotContain(organization, "no key is made for a project that no longer exists").And.Contain(activeOrganization);
        (await ReadPointAsync(projectKey)).Should().BeNull();
        (await ReadPointAsync(activeKey)).KeyValues.Standard.Should().NotBeNull();
    }

    [Fact]
    public async Task BufferedUsageAndBindingReads_OfDeletedGoneOrRecreatedTargets_AreDropped()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var goneKey = await CreateProjectAsync(organization, ownerId, "gone");
        var lateKey = await CreateProjectAsync(organization, ownerId, "late");
        await Context.Services.GetRequiredService<IViewService>().CreateViewAsync(organization, "base", new ViewCreate { Name = "staging" }, AuditActor.Account(ownerId));
        var reader = new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions()));
        var recorder = new KeyValueUsageRecorder(Clock);
        var audit = new CosmosKeyValueAuditLog(
            Repositories,
            KeyValueOptions,
            Context.Services.GetRequiredService<IOptions<JsonSerializerSettings>>(),
            Clock,
            null,
            reader);
        var usage = Usage(recorder, audit, reader);
        var machine = new KeyValueCaller(AuditActor.Machine("m1"), true, true, KeyValueChannel.MachineMtls);

        // recorded after the points were created
        Clock.Now = DateTimeOffset.UtcNow.AddSeconds(1);
        recorder.Add(organization, "base", KeyValueUsageMeters.Writes, 3);
        recorder.Add(organization, "gone", KeyValueUsageMeters.Writes, 2);
        recorder.Add(organization, "late", KeyValueUsageMeters.Writes);
        recorder.Add(organization, "missing", KeyValueUsageMeters.Writes);
        audit.RecordBindingRead(organization, "base", Constants.DefaultViewName, "k", KeyValueProtection.Standard, machine);
        audit.RecordBindingRead(organization, "base", "staging", "k", KeyValueProtection.Standard, machine);
        audit.RecordBindingRead(organization, "gone", Constants.DefaultViewName, "k", KeyValueProtection.Standard, machine);
        audit.RecordBindingRead(organization, "late", Constants.DefaultViewName, "k", KeyValueProtection.Standard, machine);

        // before the flush: a project and a view are deleted, and "late" is an earlier project of its name
        var service = CreateService();
        await service.DeleteAccessPointAsync(goneKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteViewAsync(organization, "base", "staging", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var late = await ReadPointAsync(lateKey);
        await ReplacePointAsync(late with { CreatedAt = Clock.Now.AddMinutes(1) });

        await usage.FlushAsync(TestContext.Current.CancellationToken);

        var today = DateOnly.FromDateTime(Clock.Now.UtcDateTime);
        (await usage.GetReportAsync(organization, "base", today, today, TestContext.Current.CancellationToken)).Days
            .Should().ContainSingle().Which.Values[KeyValueUsageMeters.Writes].Should().Be(3);

        foreach (var project in new[] { "gone", "late", "missing" })
        {
            (await usage.GetReportAsync(organization, project, today, today, TestContext.Current.CancellationToken)).Days.Should().BeEmpty(project);
        }

        var reads = await audit.QueryAsync(organization, "base", new KeyValueAuditQuery { Operation = KeyValueAuditOperation.BindingRead }, TestContext.Current.CancellationToken);
        reads.Items.Should().ContainSingle().Which.View.Should().Be(Constants.DefaultViewName, "the reads of the deleted view are dropped");

        foreach (var project in new[] { "gone", "late" })
        {
            (await audit.QueryAsync(organization, project, new KeyValueAuditQuery { Operation = KeyValueAuditOperation.BindingRead }, TestContext.Current.CancellationToken))
                .Items.Should().BeEmpty(project);
        }

        recorder.Drain().Should().BeEmpty("dropped counts are not put back");
    }

    [Fact]
    public async Task UsageSnapshot_SkipsADeletedProject_AndEveryProjectOfADeletedOrganization()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var goneKey = await CreateProjectAsync(organization, ownerId, "gone");
        var (otherOwnerId, otherOrganization, _) = await CreateOrganizationAsync();
        var keyValues = Context.Services.GetRequiredService<IKeyValueService>();
        var admin = KeyValueCaller.WithSecrets(AuditActor.Account(ownerId));

        foreach (var (target, project) in new[] { (organization, "base"), (organization, "gone"), (otherOrganization, "base") })
        {
            await keyValues.SetAsync(target, project, Constants.DefaultViewName, "a", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "1" }, admin);
        }

        var service = CreateService();
        await service.DeleteAccessPointAsync(goneKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(otherOrganization, AccessCaller.Account(otherOwnerId), TestContext.Current.CancellationToken);
        var reader = new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions()));
        var usage = Usage(new KeyValueUsageRecorder(Clock), Context.Services.GetRequiredService<IKeyValueAuditLog>(), reader);
        var today = DateOnly.FromDateTime(Clock.Now.UtcDateTime);

        await usage.TakeSnapshotAsync(today, TestContext.Current.CancellationToken);

        (await usage.GetReportAsync(organization, "base", today, today, TestContext.Current.CancellationToken)).Days
            .Should().ContainSingle().Which.Values[KeyValueUsageMeters.KeysPublic].Should().Be(1);
        (await usage.GetReportAsync(organization, "gone", today, today, TestContext.Current.CancellationToken)).Days.Should().BeEmpty();
        (await usage.GetReportAsync(otherOrganization, "base", today, today, TestContext.Current.CancellationToken)).Days.Should().BeEmpty();
    }

    [Fact]
    public async Task TransferJobs_OfADeletedViewOrOrganization_FailWithoutReadingOrWriting()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await Context.Services.GetRequiredService<IViewService>().CreateViewAsync(organization, "base", new ViewCreate { Name = "staging" }, AuditActor.Account(ownerId));
        var archives = new MemoryArchives();
        var queue = new MemoryQueue();
        var transfers = new ViewTransferService(
            Context.Services.GetRequiredService<IViewTransferStore>(),
            archives,
            queue,
            Context.Services.GetRequiredService<IAnnotationService>(),
            Context.Services.GetRequiredService<IConfigurationSchemaService>(),
            Context.Services.GetRequiredService<IConfigurationTemplateService>(),
            Context.Services.GetRequiredService<IConfigurationService>(),
            Options.Create(new ViewTransferOptions()),
            TimeProvider.System,
            NullLogger<ViewTransferService>.Instance,
            new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions())));
        var actor = AuditActor.Account(ownerId);
        var ofView = await transfers.StartExportAsync(organization, "base", "staging", ViewArchiveFormat.Folder, null, actor, TestContext.Current.CancellationToken);
        var ofDefault = await transfers.StartExportAsync(organization, "base", Constants.DefaultViewName, ViewArchiveFormat.Folder, null, actor, TestContext.Current.CancellationToken);
        var service = CreateService();

        await service.DeleteViewAsync(organization, "base", "staging", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await transfers.ProcessAsync(queue.Messages[0], TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await transfers.ProcessAsync(queue.Messages[1], TestContext.Current.CancellationToken);

        var failedView = await transfers.GetExportAsync(organization, "base", "staging", ofView.Id, TestContext.Current.CancellationToken);
        failedView.Status.Should().Be(ViewTransferStatus.Failed);
        failedView.Error.Should().Be("The view was deleted.");
        var failedDefault = await transfers.GetExportAsync(organization, "base", Constants.DefaultViewName, ofDefault.Id, TestContext.Current.CancellationToken);
        failedDefault.Status.Should().Be(ViewTransferStatus.Failed);
        failedDefault.Error.Should().Be("The organization was deleted.");
        archives.Names.Should().BeEmpty("no archive is written for a deleted target");
    }

    // What GET v1/access/account needs to leave deleted targets out of the account's map: the keys deleted by their own
    // stamp, by their organization's, or as a stub of a purged target.
    [Fact]
    public async Task DeletedKeys_OfAnAccountsMap_AreTheStampedPointsStubsAndProjectsOfADeletedOrganization()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var stubKey = await CreateProjectAsync(organization, ownerId, "stub");
        var service = CreateService();
        await service.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var stub = await ReadPointAsync(stubKey);
        await ReplacePointAsync(new AccessPointEntity
        {
            Key = stubKey,
            AccessMap = new(),
            Deletion = new AccessPointDeletionEntity { DeletionId = "purged", DeletedAt = Clock.Now, DeletedBy = AuditActor.System, PurgeAfter = Clock.Now, PurgedAt = Clock.Now },
            CreatedAt = stub.CreatedAt,
            Instance = stub.Instance,
            TimeToLiveInSeconds = 3600,
        });
        var reader = new CosmosDeletionStateReader(Repositories, SystemOptions, new MemoryCache(new MemoryCacheOptions()));
        var map = (await Access.GetAccountAsync(ownerId)).AccessMap.Keys.Append($"{organization}.missing").ToList();

        (await reader.GetDeletedKeysAsync(map, TestContext.Current.CancellationToken)).Should().BeEquivalentTo(webKey, stubKey);

        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await reader.GetDeletedKeysAsync(map, TestContext.Current.CancellationToken)).Should().BeEquivalentTo(
            organization, projectKey, webKey, stubKey, $"{organization}.missing");
    }

    private CosmosKeyValueUsageService Usage(IKeyValueUsageRecorder recorder, IKeyValueAuditLog audit, IDeletionStateReader reader)
    {
        return new CosmosKeyValueUsageService(
            recorder,
            Context.Services.GetRequiredService<IKeyValueUsageStore>(),
            audit,
            Context.Services.GetRequiredService<CosmosOrganizationCatalog>(),
            Repositories,
            KeyValueOptions,
            Clock,
            null,
            reader);
    }

    // The Standard provider of the suite, recording which organizations' keys were asked for.
    private sealed class RecordingKeyProvider : IKeyEncryptionProvider
    {
        private readonly FakeKeyEncryptionProvider _inner = new();
        private readonly List<string> _organizations = [];

        public KeyValueProtection Protection => _inner.Protection;

        public IReadOnlyList<string> Organizations
        {
            get
            {
                lock (_organizations)
                {
                    return _organizations.ToList();
                }
            }
        }

        public Task<ProtectionKeyInfo> EnsureKeyAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
        {
            Record(scope);
            return _inner.EnsureKeyAsync(scope, policy, cancellationToken);
        }

        public Task<WrappedDataKey> WrapAsync(KeyValueScope scope, KeyValuePolicy policy, ReadOnlyMemory<byte> dataKey, CancellationToken cancellationToken = default)
        {
            Record(scope);
            return _inner.WrapAsync(scope, policy, dataKey, cancellationToken);
        }

        public Task<byte[]> UnwrapAsync(KeyValueScope scope, KeyValuePolicy policy, EncryptedValue value, CancellationToken cancellationToken = default)
        {
            Record(scope);
            return _inner.UnwrapAsync(scope, policy, value, cancellationToken);
        }

        public Task<ProtectionKeyInfo> GetKeyInfoAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
        {
            Record(scope);
            return _inner.GetKeyInfoAsync(scope, policy, cancellationToken);
        }

        public Task<ProtectionKeyInfo> RotateAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
        {
            Record(scope);
            return _inner.RotateAsync(scope, policy, cancellationToken);
        }

        private void Record(KeyValueScope scope)
        {
            lock (_organizations)
            {
                _organizations.Add(scope.Organization);
            }
        }
    }

    // The policy store of a run that listed its projects earlier.
    private sealed class ListedPolicyStore(
        IKeyValuePolicyStore inner,
        IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)> listed)
        : IKeyValuePolicyStore
    {
        public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetAsync(organization, project, cancellationToken);

        public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetCurrentAsync(organization, project, cancellationToken);

        public Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetScopeAsync(organization, project, cancellationToken);

        public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default) => inner.SetAsync(organization, project, policy, caller, cancellationToken);

        public Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(listed);
    }

    private sealed class MemoryQueue : IViewTransferQueue
    {
        public List<ViewTransferMessage> Messages { get; } = [];

        public Task EnqueueAsync(ViewTransferMessage message, CancellationToken cancellationToken = default)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryArchives : IViewArchiveStorage
    {
        private readonly Dictionary<string, byte[]> _archives = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Names => _archives.Keys;

        public async Task UploadAsync(string name, Stream content, CancellationToken cancellationToken = default)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            _archives[name] = buffer.ToArray();
        }

        public Task<Stream> OpenReadAsync(string name, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<Stream>(_archives.TryGetValue(name, out var content) ? new MemoryStream(content) : null);
        }

        public Task DeleteAsync(string name, CancellationToken cancellationToken = default)
        {
            _archives.Remove(name);
            return Task.CompletedTask;
        }

        public Task<int> DeleteOlderThanAsync(DateTimeOffset threshold, CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> DeleteByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
        {
            var names = _archives.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            names.ForEach(name => _archives.Remove(name));
            return Task.FromResult(names.Count);
        }
    }
}
