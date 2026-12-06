#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using _42.Platform.Storyteller.Transferring;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The change record of every configuration write (spec 424-49, 2.5): one record of the addressed key, committed in the
// batch of the write, and none for a write that changes nothing. The service under test runs over an
// InterceptedRepositoryProvider, so each test sees the batch of its write; every test has its own project. The key is a
// unit of execution, which has no descendants, so no invalidation adds records of its own.
public class ConfigurationChangeRecordTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string View = Constants.DefaultViewName;
    private const int DefaultRetentionSeconds = 168 * 3600;

    // Two documents of this size do not fit one batch (CosmosConfigurationService.MaxBatchPayloadBytes, 1.5 MB): an
    // update between them archives the old version alone and replaces the row in a batch of its own.
    private const int LargeDocumentCharacters = 800_000;

    // An actor with a display name, which no record keeps.
    private static readonly AuditActor Writer = AuditActor.Account("user_cfg_writer", "Configuration Writer");

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    [Fact]
    public async Task CreateAndUpdate_RecordEachWriteInItsBatch()
    {
        var key = await CreateKeyAsync("chg-cfg-write");
        var (configs, storage) = CreateService();

        var created = await NewRecordsAsync(key, () => configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer));
        var createdRecord = created.Should().ContainSingle().Subject;
        ShouldBeTheRecordOf(key, createdRecord, ChangeOperations.Written, 1);
        storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Create, RowId(key))).RecordIdOf().Should().Be(createdRecord.Id);

        storage.Interceptor.Reset();
        var updated = await NewRecordsAsync(key, () => configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 2 }"""), Writer));
        var updatedRecord = updated.Should().ContainSingle().Subject;
        ShouldBeTheRecordOf(key, updatedRecord, ChangeOperations.Written, 2);

        var write = storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Replace, RowId(key)));
        write.RecordIdOf().Should().Be(updatedRecord.Id);
        write.Writes.Select(operation => operation.Kind).Should().Equal(BatchOperationKind.Create, BatchOperationKind.Replace);
    }

    [Fact]
    public async Task Patch_RecordsPatched()
    {
        var key = await CreateKeyAsync("chg-cfg-patch");
        var (configs, storage) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(key, () => configs.PatchConfigurationAsync(key, JArray.Parse("""[{ "op": "replace", "path": "/a", "value": 2 }]"""), Writer));

        var record = records.Should().ContainSingle().Subject;
        ShouldBeTheRecordOf(key, record, ChangeOperations.Patched, 2);
        storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Replace, RowId(key))).RecordIdOf().Should().Be(record.Id);
    }

    [Fact]
    public async Task Clear_RecordsClearedWithTheArchivedVersion()
    {
        var key = await CreateKeyAsync("chg-cfg-clear");
        var (configs, storage) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 2 }"""), Writer);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(key, async () => (await configs.ClearConfigurationAsync(key, Writer)).Should().BeTrue());

        var record = records.Should().ContainSingle().Subject;
        ShouldBeTheRecordOf(key, record, ChangeOperations.Cleared, 2);
        storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Delete, RowId(key))).RecordIdOf().Should().Be(record.Id);
    }

    // A restore after a clear creates the row again, a restore over a stored version writes the next one.
    [Fact]
    public async Task Restore_RecordsRestoredWithTheNewVersion()
    {
        var key = await CreateKeyAsync("chg-cfg-restore");
        var (configs, _) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 2 }"""), Writer);

        VersionRestoreResult? overStored = null;
        var records = await NewRecordsAsync(key, async () => overStored = await configs.RestoreConfigurationVersionAsync(key, 1, Writer));
        overStored!.Outcome.Should().Be(VersionRestoreOutcome.Restored);
        ShouldBeTheRecordOf(key, records.Should().ContainSingle().Subject, ChangeOperations.Restored, overStored.Version);

        await configs.ClearConfigurationAsync(key, Writer);
        VersionRestoreResult? afterClear = null;
        records = await NewRecordsAsync(key, async () => afterClear = await configs.RestoreConfigurationVersionAsync(key, 2, Writer));
        afterClear!.Outcome.Should().Be(VersionRestoreOutcome.Restored);
        ShouldBeTheRecordOf(key, records.Should().ContainSingle().Subject, ChangeOperations.Restored, afterClear.Version);
    }

    [Fact]
    public async Task Import_RecordsImported()
    {
        var key = await CreateKeyAsync("chg-cfg-import");
        var (configs, _) = CreateService();
        var options = new ViewImportOptions { Actor = Writer, Existing = ViewImportExisting.Overwrite };

        var created = await NewRecordsAsync(key, () => configs.ImportConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), options, new ViewImportOverlay()));
        ShouldBeTheRecordOf(key, created.Should().ContainSingle().Subject, ChangeOperations.Imported, 1);

        var updated = await NewRecordsAsync(key, () => configs.ImportConfigurationAsync(key, JObject.Parse("""{ "b": 2 }"""), options, new ViewImportOverlay()));
        ShouldBeTheRecordOf(key, updated.Should().ContainSingle().Subject, ChangeOperations.Imported, 2);
    }

    // The force delete of a stored version archives it as a clear does, and names it Deleted.
    [Fact]
    public async Task ForceDelete_RecordsDeletedWithTheArchivedVersion()
    {
        var key = await CreateKeyAsync("chg-cfg-delete");
        var (configs, _) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);

        var records = await NewRecordsAsync(key, () => configs.DeleteAsync(key, Writer));

        ShouldBeTheRecordOf(key, records.Should().ContainSingle().Subject, ChangeOperations.Deleted, 1);
    }

    [Fact]
    public async Task WritesThatChangeNothing_RecordNothing()
    {
        var key = await CreateKeyAsync("chg-cfg-noop");
        var (configs, storage) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(key, async () =>
        {
            await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
            await configs.PatchConfigurationAsync(key, JArray.Parse("""[{ "op": "replace", "path": "/a", "value": 1 }]"""), Writer);
            (await configs.RestoreConfigurationVersionAsync(key, 1, Writer)).Outcome.Should().Be(VersionRestoreOutcome.Unchanged);
            await configs.ImportConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), new ViewImportOptions { Actor = Writer }, new ViewImportOverlay());
        });

        records.Should().BeEmpty();
        storage.Interceptor.Batches.Should().BeEmpty("nothing changed, so nothing was written");

        await configs.ClearConfigurationAsync(key, Writer);
        records = await NewRecordsAsync(key, async () => (await configs.ClearConfigurationAsync(key, Writer)).Should().BeFalse());
        records.Should().BeEmpty("a cleared configuration has nothing to clear");
    }

    [Fact]
    public async Task WithoutChangeEvents_TheWritesRecordNothing()
    {
        var key = await CreateKeyAsync("chg-cfg-off");
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.DisabledRecorder());

        var records = await NewRecordsAsync(key, async () =>
        {
            await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);
            await configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 2 }"""), Writer);
            await configs.PatchConfigurationAsync(key, JArray.Parse("""[{ "op": "replace", "path": "/a", "value": 3 }]"""), Writer);
            await configs.RestoreConfigurationVersionAsync(key, 1, Writer);
            await configs.ClearConfigurationAsync(key, Writer);
        });

        records.Should().BeEmpty();
        storage.Interceptor.Batches.Should().NotBeEmpty().And.OnlyContain(batch => !batch.HasChangeRecord);
        storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Create, RowId(key))).Operations.Should().ContainSingle("the create writes the row alone, as before change events");
    }

    // A version too large to share a batch with its archive: the archive is written alone, then the replace in a batch
    // with its record (spec 424-49, 2.5, the large path).
    [Fact]
    public async Task LargeUpdate_ArchivesAlone_AndRecordsWithTheReplace()
    {
        var key = await CreateKeyAsync("chg-cfg-large");
        var (configs, storage) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, Large('a'), Writer);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(key, () => configs.CreateOrUpdateConfigurationAsync(key, Large('b'), Writer));

        var record = records.Should().ContainSingle().Subject;
        ShouldBeTheRecordOf(key, record, ChangeOperations.Written, 2);
        var write = storage.Interceptor.Batches.Should().ContainSingle("the archive is written alone, the replace in a batch with its record").Subject;
        write.Writes.Should().Equal(new RecordedOperation(BatchOperationKind.Replace, RowId(key), write.Writes[0].IfMatchEtag));
        write.RecordIdOf().Should().Be(record.Id);
        await ShouldStoreAsync(configs, key, version: 2, 'b');
    }

    // The batch of the replace and its record above the request limit: the replace is written alone, then the record.
    [Fact]
    public async Task LargeUpdate_AboveTheRequestLimitWithTheRecord_ReplacesAloneAndRecordsAfter()
    {
        var key = await CreateKeyAsync("chg-cfg-large-413");
        var (configs, storage) = CreateService();
        await configs.CreateOrUpdateConfigurationAsync(key, Large('a'), Writer);
        storage.Interceptor.Reset();
        storage.Interceptor.BeforeBatch = batch => TooLargeWithItsRecord(batch, key);

        var records = await NewRecordsAsync(key, () => configs.CreateOrUpdateConfigurationAsync(key, Large('b'), Writer));

        var failed = storage.Interceptor.Batches.Should().ContainSingle().Subject;
        failed.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        var record = records.Should().ContainSingle("the record follows the replace once").Subject;
        ShouldBeTheRecordOf(key, record, ChangeOperations.Written, 2);
        record.Id.Should().Be(failed.RecordIdOf(), "the record of the failed batch is written on its own");
        await ShouldStoreAsync(configs, key, version: 2, 'b');
    }

    // A record that cannot be written after its change loses only the change's events: the write succeeds and the
    // failure is logged.
    [Fact]
    public async Task LargeUpdate_RecordFailingAfterTheReplace_KeepsTheWriteAndLogs()
    {
        var key = await CreateKeyAsync("chg-cfg-large-lost");
        var logger = new CollectingLogger<ChangeRecorder>();
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder(logger));
        await configs.CreateOrUpdateConfigurationAsync(key, Large('a'), Writer);
        storage.Interceptor.Reset();
        storage.Interceptor.BeforeBatch = batch => TooLargeWithItsRecord(batch, key);
        storage.Interceptor.BeforeCreate = item => Task.FromResult<HttpStatusCode?>(item is ChangeRecordEntity ? HttpStatusCode.ServiceUnavailable : null);

        Configuration? written = null;
        var records = await NewRecordsAsync(key, async () => written = await configs.CreateOrUpdateConfigurationAsync(key, Large('b'), Writer));

        written!.Version.Should().Be(2);
        records.Should().BeEmpty();
        await ShouldStoreAsync(configs, key, version: 2, 'b');
        logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning && entry.Exception is CosmosException)
            .Which.Message.Should().Contain(storage.Interceptor.Batches.Single().RecordIdOf());
    }

    // Without change events the large path writes the archive and the replace alone, as it did before them.
    [Fact]
    public async Task LargeUpdate_WithoutChangeEvents_ReplacesAloneAndRecordsNothing()
    {
        var key = await CreateKeyAsync("chg-cfg-large-off");
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.DisabledRecorder());
        await configs.CreateOrUpdateConfigurationAsync(key, Large('a'), Writer);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(key, () => configs.CreateOrUpdateConfigurationAsync(key, Large('b'), Writer));

        records.Should().BeEmpty();
        storage.Interceptor.Batches.Should().BeEmpty("the archive and the replace are written alone");
        await ShouldStoreAsync(configs, key, version: 2, 'b');
    }

    // A batch that only its record pushes above the request limit runs again without it, and the record follows on its
    // own: the create, the update and the clear all commit, each with its one record.
    [Fact]
    public async Task BatchAboveTheRequestLimitWithItsRecord_CommitsWithoutItAndRecordsAfter()
    {
        var key = await CreateKeyAsync("chg-cfg-413");
        var (configs, storage) = CreateService();

        async Task ShouldRecordAfterAsync(Func<Task> write, string operation, ulong version)
        {
            storage.Interceptor.Reset();
            storage.Interceptor.BeforeBatch = batch => Task.FromResult<HttpStatusCode?>(batch.HasChangeRecord ? HttpStatusCode.RequestEntityTooLarge : null);
            var records = await NewRecordsAsync(key, write);
            var batches = storage.Interceptor.Batches;

            batches.Should().HaveCount(2, "the batch with the record, then the same batch without it");
            batches[0].StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
            batches[1].HasChangeRecord.Should().BeFalse();
            batches[1].Operations.Should().Equal(batches[0].Writes, "the second batch is the write of the first");
            var record = records.Should().ContainSingle().Subject;
            ShouldBeTheRecordOf(key, record, operation, version);
            record.Id.Should().Be(batches[0].RecordIdOf());
        }

        await ShouldRecordAfterAsync(() => configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer), ChangeOperations.Written, 1);
        await ShouldRecordAfterAsync(() => configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 2 }"""), Writer), ChangeOperations.Written, 2);
        await ShouldRecordAfterAsync(async () => (await configs.ClearConfigurationAsync(key, Writer)).Should().BeTrue(), ChangeOperations.Cleared, 2);
    }

    // A batch too large without its record too fails as it did before change events.
    [Fact]
    public async Task BatchAboveTheRequestLimitWithoutItsRecord_FailsAsBefore()
    {
        var key = await CreateKeyAsync("chg-cfg-413-both");
        var (configs, storage) = CreateService();
        storage.Interceptor.BeforeBatch = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.RequestEntityTooLarge);

        var write = () => configs.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Writer);

        await write.Should().ThrowAsync<ConfigurationStorageException>();
        storage.Interceptor.Batches.Should().HaveCount(2);
        (await Context.ReadChangeRecordsAsync(key)).Where(record => record.Changes.Any(entry => entry.Kind == ChangeKind.Configuration)).Should().BeEmpty();
    }

    // The force delete of a cache row (version 0) changes nothing logical, so it records nothing.
    [Fact]
    public async Task ForceDeleteOfACacheRow_RecordsNothing()
    {
        var key = await CreateKeyAsync("chg-cfg-cache-row");
        var responsibility = FullKey.Create(key.Annotation.GetResponsibilityKey(), key);
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), Writer);
        await Configurations.GetRawConfigurationAsync(key);
        var repository = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(key.OrganizationName);
        var row = await repository.Container.ReadItemAsync<JObject>(RowId(key), key.GetCosmosPartitionKey());
        row.Resource.Value<ulong>("Version").Should().Be(0, "the read cached the calculation in a row of its own");
        var (configs, _) = CreateService();

        var records = await NewRecordsAsync(key, () => configs.DeleteAsync(key, Writer));

        records.Should().BeEmpty();
        var read = () => repository.Container.ReadItemAsync<JObject>(RowId(key), key.GetCosmosPartitionKey());
        (await read.Should().ThrowAsync<CosmosException>()).Which.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static string RowId(FullKey key)
    {
        return $"{key.ViewName}.cnf.{key.Annotation}";
    }

    private static void ShouldBeTheRecordOf(FullKey key, ChangeRecordEntity record, string operation, ulong version)
    {
        record.Changes.Should().Equal(ChangeEntry.ForConfiguration(key.Annotation.ToString(), operation, ChangeCause.Direct, version));
        record.Organization.Should().Be(key.OrganizationName);
        record.PartitionKey.Should().Be(key.GetPartitionKey());
        record.Project.Should().Be(key.ProjectName);
        record.View.Should().Be(key.ViewName);
        record.RecordKind.Should().Be(ChangeRecordEntity.Kind);
        record.Actor.Should().Be(ChangeActor.From(Writer), "the record keeps the reference of the actor, without the display name");
        record.Origin.Should().BeNull();
        record.TimeToLiveInSeconds.Should().Be(DefaultRetentionSeconds);
        record.ToRecord().Time.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
    }

    // A document of LargeDocumentCharacters characters.
    private static JObject Large(char character)
    {
        return new JObject { ["blob"] = new string(character, LargeDocumentCharacters) };
    }

    // Fails the batch that replaces the row with its record as above the request limit.
    private static Task<HttpStatusCode?> TooLargeWithItsRecord(RecordedBatch batch, FullKey key)
    {
        return Task.FromResult<HttpStatusCode?>(batch.HasChangeRecord && batch.Contains(BatchOperationKind.Replace, RowId(key))
            ? HttpStatusCode.RequestEntityTooLarge
            : null);
    }

    // The stored row is the version, of the large document of the character.
    private static async Task ShouldStoreAsync(CosmosConfigurationService configs, FullKey key, ulong version, char character)
    {
        var versions = await configs.GetConfigurationVersionsAsync(key);
        versions.Select(entry => (ulong)entry.Version).Should().Contain(version);
        var content = await configs.GetConfigurationVersionContentAsync(key, (uint)version);
        content!.Content["blob"]!.Value<string>().Should().Be(new string(character, LargeDocumentCharacters));
    }

    private (CosmosConfigurationService Configs, InterceptedRepositoryProvider Storage) CreateService()
    {
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        return (ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder()), storage);
    }

    private async Task<FullKey> CreateKeyAsync(string project)
    {
        var annotationKey = AnnotationKey.CreateUnitOfExecution("s", "r", "c", "u");
        await Annotations.CreateAnnotationsFromStringAsync(TestConstants.Organization, project, View, [annotationKey.ToString()], AnnotationServiceTestExtensions.TestActor);
        return FullKey.Create(annotationKey, TestConstants.Organization, project, View);
    }

    // The records the action left in the partition of the key.
    private async Task<IReadOnlyList<ChangeRecordEntity>> NewRecordsAsync(FullKey key, Func<Task> action)
    {
        var before = (await Context.ReadChangeRecordsAsync(key)).Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        await action();
        return (await Context.ReadChangeRecordsAsync(key)).Where(record => !before.Contains(record.Id)).ToList();
    }

    // The entries the code under test logs, for the checks of a failure it only logs.
    private sealed class CollectingLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries => _entries.ToArray();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entries.Enqueue((logLevel, formatter(state, exception), exception));
        }
    }
}
