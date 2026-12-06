#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using _42.Platform.Storyteller.Entities.KeyValues;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The change records of the key/value writes against Cosmos DB (spec 424-49, 2.5): every logical write of a pair records
// its key, version and level in the batch of the write, in the partition of the view's pairs, and never anything of the
// value. The answers of Cosmos DB come from the emulator: a concurrent writer is a real one, and only an answer that
// cannot be provoked (an item gone or changed between the read and the batch) is given by the interceptor. Without
// change events the service writes as before them. Every test has its own project.
public class KeyValueChangeRecordStoreTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string SecretValue = "s3cr3t-value-of-the-pair";

    // Cosmos DB's limit of operations in one transactional batch.
    private const int MaxBatchOperations = 100;

    // An actor with a display name, which no record keeps.
    private static readonly AuditActor Admin = AuditActor.Account("user_kv_admin", "Key Value Admin");
    private static readonly KeyValueCaller Caller = KeyValueCaller.WithSecrets(Admin);

    private IKeyValuePolicyService Policies => Context.Services.GetRequiredService<IKeyValuePolicyService>();

    [Fact]
    public async Task Lifecycle_RecordsEveryWriteOfThePairInItsBatch()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("chg-life");
        var policy = new KeyValuePolicyUpdate
        {
            AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm],
        };
        await Policies.UpdateAsync(Org, project, policy, Caller);
        var (keyValues, storage) = CreateService();
        const string key = "db.password";

        async Task ShouldRecordAsync(Func<Task> write, string operation, ulong version, KeyValueProtection protection)
        {
            storage.Interceptor.Reset();
            var records = await NewRecordsAsync(project, write);
            var record = records.Should().ContainSingle($"{operation} writes one record").Subject;

            record.Changes.Should().Equal(ChangeEntry.ForKeyValue(key, operation, version, protection));
            ShouldBeTheRecordsOfTheWrite(project, records);
            storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).Should().ContainSingle()
                .Which.RecordIdOf().Should().Be(record.Id, "the record commits with the write");
        }

        await ShouldRecordAsync(() => keyValues.SetAsync(Org, project, View, key, Secret(SecretValue), Caller), ChangeOperations.Created, 1, KeyValueProtection.Standard);
        await ShouldRecordAsync(() => keyValues.SetAsync(Org, project, View, key, Secret(SecretValue + "-2"), Caller), ChangeOperations.Updated, 2, KeyValueProtection.Standard);
        await ShouldRecordAsync(
            () => keyValues.ProtectAsync(Org, project, View, new KeyValueBulkRequest { Keys = [key], Protection = KeyValueProtection.Hsm }, Caller),
            ChangeOperations.Reprotected,
            3,
            KeyValueProtection.Hsm);
        await ShouldRecordAsync(() => keyValues.DeleteAsync(Org, project, View, key, new KeyValueDeleteOptions(), Caller), ChangeOperations.Deleted, 3, KeyValueProtection.Hsm);
        await ShouldRecordAsync(() => keyValues.RestoreAsync(Org, project, View, new KeyValueBulkRequest { Keys = [key] }, Caller), ChangeOperations.Restored, 3, KeyValueProtection.Hsm);
        await ShouldRecordAsync(
            () => keyValues.DeleteAsync(Org, project, View, key, new KeyValueDeleteOptions { Permanent = true }, Caller),
            ChangeOperations.Purged,
            3,
            KeyValueProtection.Hsm);

        (await keyValues.GetVersionsAsync(Org, project, View, key)).Should().BeEmpty("the pair is gone, its records stay");
        (await Context.ReadChangeRecordsAsync(PartitionKeys.GetKeyValues(project, View))).Should().HaveCount(6);
    }

    [Fact]
    public async Task WritesThatChangeNothing_RecordNothing()
    {
        var project = $"kv-chg-noop-{Guid.NewGuid():N}"[..24];
        var (keyValues, storage) = CreateService();
        await keyValues.SetAsync(Org, project, View, "flag", Public("on"), Caller);
        storage.Interceptor.Reset();

        var records = await NewRecordsAsync(project, async () =>
        {
            await keyValues.SetAsync(Org, project, View, "flag", Public("on"), Caller);
            (await keyValues.RestoreAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["flag"] }, Caller)).Items.Single().Outcome.Should().NotBe(KeyValueBulkOutcome.Done);
            (await keyValues.DeleteAsync(Org, project, View, "missing", new KeyValueDeleteOptions(), Caller)).Should().BeFalse();
        });

        records.Should().BeEmpty();
        storage.Interceptor.Batches.Should().BeEmpty();
    }

    [Fact]
    public async Task Purge_OfADeletedPair_RecordsPurged()
    {
        var project = $"kv-chg-purge-{Guid.NewGuid():N}"[..24];
        var (keyValues, _) = CreateService();
        await keyValues.SetAsync(Org, project, View, "temp", Public("x"), Caller);
        await keyValues.DeleteAsync(Org, project, View, "temp", new KeyValueDeleteOptions(), Caller);

        var records = await NewRecordsAsync(project, async () =>
            (await keyValues.PurgeAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["temp"] }, Caller)).Items.Single().Outcome.Should().Be(KeyValueBulkOutcome.Done));

        records.Should().ContainSingle().Which.Changes.Should().Equal(ChangeEntry.ForKeyValue("temp", ChangeOperations.Purged, 1, KeyValueProtection.Public));
        ShouldBeTheRecordsOfTheWrite(project, records);
    }

    // An import writes 49 keys a batch and their record: a new key is one create, a changed one its version and the
    // replace, so a batch keeps within 99 operations and the record.
    [Fact]
    public async Task Import_RecordsEachChunkOf49KeysInItsBatch()
    {
        var project = $"kv-chg-import-{Guid.NewGuid():N}"[..24];
        var (keyValues, storage) = CreateService();
        var keys = Enumerable.Range(0, 110).Select(index => $"app.key{index:000}").ToList();

        var created = await NewRecordsAsync(project, () => keyValues.ImportAsync(Org, project, View, Document(keys, "one"), new KeyValueImportOptions(), Caller));

        created.Select(record => record.Changes.Count).Should().BeEquivalentTo([49, 49, 12]);
        created.Entries().Select(entry => entry.Key).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(keys);
        created.Entries().Should().OnlyContain(entry => entry.Operation == ChangeOperations.Created && entry.Version == 1 && entry.Protection == KeyValueProtection.Public);
        ShouldBeTheRecordsOfTheWrite(project, created);

        var recorded = storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).ToList();
        recorded.Select(batch => batch.RecordIdOf()).Should().BeEquivalentTo(created.Select(record => record.Id));
        recorded.Should().OnlyContain(batch => batch.Operations.Count <= MaxBatchOperations);

        var updated = await NewRecordsAsync(project, () => keyValues.ImportAsync(Org, project, View, Document(keys.Take(60), "two"), new KeyValueImportOptions(), Caller));

        updated.Select(record => record.Changes.Count).Should().BeEquivalentTo([49, 11]);
        updated.Entries().Should().OnlyContain(entry => entry.Operation == ChangeOperations.Updated && entry.Version == 2);
        updated.Entries().Select(entry => entry.Key).Should().BeEquivalentTo(keys.Take(60));
    }

    // A concurrent first write of the key makes the batch of the create answer 409; the next attempt updates the key the
    // other writer created, and only that update is recorded.
    [Fact]
    public async Task Create_ConflictWithAnotherWriter_RecordsTheUpdateOfTheirKey()
    {
        var project = $"kv-chg-race-{Guid.NewGuid():N}"[..24];
        var (keyValues, storage) = CreateService();
        var other = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, ChangeRecordTestHelpers.DisabledRecorder());
        var raced = false;
        storage.Interceptor.BeforeBatch = async batch =>
        {
            if (!raced && batch.Contains(BatchOperationKind.Create, "kv.db.host"))
            {
                raced = true;
                await other.SetAsync(Org, project, View, "db.host", Public("sql-0"), Caller);
            }

            return null;
        };

        KeyValue? written = null;
        var records = await NewRecordsAsync(project, async () => written = await keyValues.SetAsync(Org, project, View, "db.host", Public("sql-1"), Caller));

        written!.Version.Should().Be(2);
        var batches = storage.Interceptor.Batches;
        batches.Should().HaveCount(2);
        batches[0].StatusCode.Should().Be(HttpStatusCode.Conflict, "the other writer created the key first");
        batches[1].Writes.Select(operation => operation.Kind).Should().Equal(BatchOperationKind.Create, BatchOperationKind.Replace);
        var record = records.Should().ContainSingle("the failed batch committed nothing, its record included").Subject;
        record.Id.Should().Be(batches[1].RecordIdOf());
        record.Changes.Should().Equal(ChangeEntry.ForKeyValue("db.host", ChangeOperations.Updated, 2, KeyValueProtection.Public));
    }

    // A write over a deleted key brings it back: a create for whoever saw it deleted, as the import counts it.
    [Fact]
    public async Task Update_OfADeletedKey_RecordsCreated()
    {
        var project = $"kv-chg-again-{Guid.NewGuid():N}"[..24];
        var (keyValues, _) = CreateService();
        await keyValues.SetAsync(Org, project, View, "flag", Public("on"), Caller);
        await keyValues.DeleteAsync(Org, project, View, "flag", new KeyValueDeleteOptions(), Caller);

        var records = await NewRecordsAsync(project, () => keyValues.SetAsync(Org, project, View, "flag", Public("off"), Caller));

        records.Should().ContainSingle().Which.Changes.Should().Equal(ChangeEntry.ForKeyValue("flag", ChangeOperations.Created, 2, KeyValueProtection.Public));
    }

    // A permanent delete removes the versions in batches of their own and records the purge with the delete of the
    // catalog item; an item gone meanwhile needs nothing, not even a record, and an item changed meanwhile is busy.
    [Fact]
    public async Task PermanentDelete_RecordsWithTheCatalogItem_AndKeepsTheAnswersOfTheDelete()
    {
        var project = $"kv-chg-perm-{Guid.NewGuid():N}"[..24];
        var (keyValues, storage) = CreateService();
        var permanent = new KeyValueDeleteOptions { Permanent = true };

        foreach (var key in new[] { "host", "port" })
        {
            await keyValues.SetAsync(Org, project, View, key, Public("a"), Caller);
            await keyValues.SetAsync(Org, project, View, key, Public("b"), Caller);
            await keyValues.SetAsync(Org, project, View, key, Public("c"), Caller);
        }

        // the catalog item changed between the read and the delete
        storage.Interceptor.Reset();
        storage.Interceptor.BeforeBatch = batch => Answer(batch, HttpStatusCode.PreconditionFailed);
        var busy = () => keyValues.DeleteAsync(Org, project, View, "host", permanent, Caller);
        await busy.Should().ThrowAsync<ConflictException>();

        // the catalog item gone between the read and the delete
        storage.Interceptor.Reset();
        storage.Interceptor.BeforeBatch = batch => Answer(batch, HttpStatusCode.NotFound);
        var gone = await NewRecordsAsync(project, async () => (await keyValues.DeleteAsync(Org, project, View, "host", permanent, Caller)).Should().BeTrue());
        gone.Should().BeEmpty("nothing was deleted, so nothing is recorded");

        // a key with its versions: they go first, in batches of their own
        storage.Interceptor.Reset();
        var purged = await NewRecordsAsync(project, async () => (await keyValues.DeleteAsync(Org, project, View, "port", permanent, Caller)).Should().BeTrue());

        var record = purged.Should().ContainSingle().Subject;
        record.Changes.Should().Equal(ChangeEntry.ForKeyValue("port", ChangeOperations.Purged, 3, KeyValueProtection.Public));
        var batches = storage.Interceptor.Batches;
        batches.Where(batch => !batch.HasChangeRecord).Should().NotBeEmpty()
            .And.OnlyContain(batch => batch.Operations.All(operation => operation.Kind == BatchOperationKind.Delete && operation.Id.StartsWith("kvv.", StringComparison.Ordinal)));
        var last = batches.Should().ContainSingle(batch => batch.HasChangeRecord).Subject;
        last.Writes.Should().ContainSingle().Which.Should().Match<RecordedOperation>(operation => operation.Kind == BatchOperationKind.Delete && operation.Id == "kv.port");
        last.RecordIdOf().Should().Be(record.Id);
        (await keyValues.GetAsync(Org, project, View, "port", new KeyValueReadOptions { IncludeDeleted = true }, Caller)).Should().BeNull();
        (await keyValues.GetAsync(Org, project, View, "host", new KeyValueReadOptions(), Caller)).Should().NotBeNull("the answers of the interceptor deleted nothing");

        static Task<HttpStatusCode?> Answer(RecordedBatch batch, HttpStatusCode status)
        {
            return Task.FromResult<HttpStatusCode?>(batch.HasChangeRecord && batch.Contains(BatchOperationKind.Delete, "kv.host") ? status : null);
        }
    }

    // A batch of the import that fails commits nothing, its record included; each of its keys is then written alone and
    // records itself.
    [Fact]
    public async Task Import_FailedBatch_RecordsEachKeyThroughItsSingleWrite()
    {
        var project = $"kv-chg-imp-fall-{Guid.NewGuid():N}"[..24];
        var (keyValues, storage) = CreateService();
        var failed = false;
        storage.Interceptor.BeforeBatch = batch =>
        {
            var fail = !failed && batch.Writes.Count > 1;
            failed |= fail;
            return Task.FromResult<HttpStatusCode?>(fail ? HttpStatusCode.Conflict : null);
        };

        KeyValueImportResult? result = null;
        var records = await NewRecordsAsync(project, async () => result = await keyValues.ImportAsync(Org, project, View, Document(["a", "b"], "v"), new KeyValueImportOptions(), Caller));

        result!.IsComplete.Should().BeTrue();
        var batches = storage.Interceptor.Batches;
        batches.Should().HaveCount(3, "the batch of the import, then one create of each key");
        batches[0].StatusCode.Should().Be(HttpStatusCode.Conflict);
        records.Select(record => record.Id).Should().NotContain(batches[0].RecordIdOf());
        records.Select(record => record.Changes.Should().ContainSingle().Subject).Should().BeEquivalentTo(
        [
            ChangeEntry.ForKeyValue("a", ChangeOperations.Created, 1, KeyValueProtection.Public),
            ChangeEntry.ForKeyValue("b", ChangeOperations.Created, 1, KeyValueProtection.Public),
        ]);
    }

    // An import in Replace mode deletes the keys it does not list, and records those deletes.
    [Fact]
    public async Task Import_Replace_RecordsTheDeletesOfTheKeysNotListed()
    {
        var project = $"kv-chg-imp-repl-{Guid.NewGuid():N}"[..24];
        var (keyValues, _) = CreateService();
        await keyValues.SetAsync(Org, project, View, "app.kept", Public("same"), Caller);
        await keyValues.SetAsync(Org, project, View, "App.Removed", Public("old"), Caller);
        var document = new KeyValueDocument { Items = [new KeyValueDocumentItem { Key = "app.kept", Protection = KeyValueProtection.Public, Value = "same" }] };

        var records = await NewRecordsAsync(project, () => keyValues.ImportAsync(Org, project, View, document, new KeyValueImportOptions { Mode = KeyValueImportMode.Replace }, Caller));

        records.Should().ContainSingle().Which.Changes.Should().Equal(ChangeEntry.ForKeyValue("App.Removed", ChangeOperations.Deleted, 1, KeyValueProtection.Public));
    }

    // Without change events every write is as before them: the first version and the catalog item of a purge alone, an
    // update in a batch of its version and the catalog item, an import in batches of 50 keys, and no record anywhere.
    [Fact]
    public async Task WithoutChangeEvents_WritesAsBeforeAndRecordsNothing()
    {
        var project = $"kv-chg-off-{Guid.NewGuid():N}"[..24];
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var keyValues = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, storage, ChangeRecordTestHelpers.DisabledRecorder());
        var other = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, ChangeRecordTestHelpers.DisabledRecorder());
        var batches = new List<RecordedBatch>();

        async Task<IReadOnlyList<RecordedBatch>> WriteAsync(Func<Task> write)
        {
            storage.Interceptor.Reset();
            await write();
            batches.AddRange(storage.Interceptor.Batches);
            return storage.Interceptor.Batches;
        }

        var records = await NewRecordsAsync(project, async () =>
        {
            (await WriteAsync(() => keyValues.SetAsync(Org, project, View, "a", Public("1"), Caller))).Should().BeEmpty("the first version is created alone");
            (await WriteAsync(() => keyValues.SetAsync(Org, project, View, "a", Public("2"), Caller))).Should().ContainSingle()
                .Which.Operations.Select(operation => operation.Kind).Should().Equal(BatchOperationKind.Create, BatchOperationKind.Replace);
            await WriteAsync(() => keyValues.DeleteAsync(Org, project, View, "a", new KeyValueDeleteOptions(), Caller));
            await WriteAsync(() => keyValues.RestoreAsync(Org, project, View, new KeyValueBulkRequest { Keys = ["a"] }, Caller));
            (await WriteAsync(() => keyValues.DeleteAsync(Org, project, View, "a", new KeyValueDeleteOptions { Permanent = true }, Caller)))
                .Should().NotBeEmpty().And.OnlyContain(batch => batch.Operations.All(operation => operation.Id.StartsWith("kvv.", StringComparison.Ordinal)), "the catalog item is deleted alone");
            (await WriteAsync(() => keyValues.ImportAsync(Org, project, View, Document(Enumerable.Range(0, 120).Select(index => $"b{index:000}"), "x"), new KeyValueImportOptions(), Caller)))
                .Select(batch => batch.Operations.Count).Should().Equal(50, 50, 20);

            // a concurrent first write: the create alone fails with 409 and the next attempt updates the other writer's key
            storage.Interceptor.Reset();
            storage.Interceptor.BeforeCreate = async item =>
            {
                if (item is KeyValueEntity { Key: "c" })
                {
                    storage.Interceptor.BeforeCreate = null;
                    await other.SetAsync(Org, project, View, "c", Public("theirs"), Caller);
                }

                return null;
            };
            (await keyValues.SetAsync(Org, project, View, "c", Public("ours"), Caller)).Version.Should().Be(2);
            batches.AddRange(storage.Interceptor.Batches);
        });

        records.Should().BeEmpty();
        (await keyValues.GetAsync(Org, project, View, "a", new KeyValueReadOptions { IncludeDeleted = true }, Caller)).Should().BeNull();
        batches.Should().NotBeEmpty().And.OnlyContain(batch => !batch.HasChangeRecord);
    }

    private static KeyValueWrite Public(string value) => new() { Protection = KeyValueProtection.Public, Value = value };

    private static KeyValueWrite Secret(string value) => new() { Protection = KeyValueProtection.Standard, Value = value };

    private static KeyValueDocument Document(IEnumerable<string> keys, string value)
    {
        return new KeyValueDocument
        {
            Items = keys.Select(key => new KeyValueDocumentItem { Key = key, Protection = KeyValueProtection.Public, Value = $"{value}-{key}" }).ToList(),
        };
    }

    // The records of a write by the admin: in the partition of the view's pairs, without the actor's display name.
    private static void ShouldBeTheRecordsOfTheWrite(string project, IReadOnlyList<ChangeRecordEntity> records)
    {
        foreach (var record in records)
        {
            record.Organization.Should().Be(Org);
            record.PartitionKey.Should().Be(PartitionKeys.GetKeyValues(project, View));
            record.Project.Should().Be(project);
            record.View.Should().Be(View);
            record.Origin.Should().BeNull();
            record.Actor.Should().Be(ChangeActor.From(Admin));
            record.Changes.Should().OnlyContain(entry => entry.Kind == ChangeKind.KeyValue && entry.Cause == ChangeCause.Direct && entry.DeletionId == null);
        }
    }

    private (CosmosKeyValueService KeyValues, InterceptedRepositoryProvider Storage) CreateService()
    {
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        return (ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder()), storage);
    }

    // The records the action left in the partition of the view's pairs; their raw JSON never holds the secret.
    private async Task<IReadOnlyList<ChangeRecordEntity>> NewRecordsAsync(string project, Func<Task> action)
    {
        var partitionKey = PartitionKeys.GetKeyValues(project, View);
        var before = (await Context.ReadChangeRecordsAsync(partitionKey)).Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        await action();

        var raw = await Context.ReadRawChangeRecordsAsync(partitionKey);
        raw.Select(item => item.ToString()).Should().NotContain(text => text.Contains(SecretValue, StringComparison.Ordinal));
        return (await Context.ReadChangeRecordsAsync(partitionKey)).Where(record => !before.Contains(record.Id)).ToList();
    }
}
