#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// How a batch plan packs its units and where it puts the change records, without Cosmos DB (no emulator starts, none is
// wiped): the batches are recorded and answered as committed.
public class BatchPlanChangeRecordTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string View = "default";
    private const string PartitionA = "crm.rst.billing";
    private const string PartitionB = "crm.sbt.portal";

    private static readonly AuditActor Actor = new() { Kind = AuditActorKind.Account, Id = "user-1", Name = "Jane Doe" };

    [Fact]
    public async Task WithoutContext_PacksHundredOperationsAndWritesNoRecord()
    {
        var (repository, batches) = CreateRepository();

        using (var plan = new BatchPlan(repository))
        {
            AddUnits(plan, 0, PartitionA, 150, withEntries: true);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        batches.Select(batch => batch.Operations.Count).Should().BeEquivalentTo(new[] { 100, 50 });
        batches.SelectMany(batch => batch.Operations).Should().NotContain(operation => operation.Item is ChangeRecordEntity);
    }

    [Fact]
    public async Task WithDisabledRecorder_PacksAsWithoutContext()
    {
        var (repository, batches) = CreateRepository();
        var context = new ChangeContext(Organization, Project, View, ChangeActor.From(Actor), CreateRecorder(enabled: false));

        using (var plan = new BatchPlan(repository, changes: context))
        {
            AddUnits(plan, 0, PartitionA, 150, withEntries: true);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        batches.Select(batch => batch.Operations.Count).Should().BeEquivalentTo(new[] { 100, 50 });
        batches.SelectMany(batch => batch.Operations).Should().NotContain(operation => operation.Item is ChangeRecordEntity);
    }

    [Fact]
    public void ForDisabledRecorder_GivesNoContext()
    {
        ChangeContext.For(CreateRecorder(enabled: false), Organization, Project, View, Actor).Should().BeNull();
        ChangeContext.For(null, Organization, Project, View, Actor).Should().BeNull();
        ChangeContext.For(CreateRecorder(enabled: true), Organization, Project, View, Actor).Should().NotBeNull();
    }

    [Fact]
    public async Task WithEntries_KeepsOneOperationForTheRecordOfEachBatch()
    {
        var (repository, batches) = CreateRepository();

        using (var plan = new BatchPlan(repository, changes: CreateContext()))
        {
            AddUnits(plan, 0, PartitionA, 150, withEntries: true);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        batches.Select(batch => batch.Operations.Count).Should().BeEquivalentTo(new[] { 100, 52 });

        foreach (var batch in batches)
        {
            // the record is the last operation, of the entries of the batch's units only
            var record = batch.Operations[^1].Item.Should().BeOfType<ChangeRecordEntity>().Subject;
            batch.Operations.Take(batch.Operations.Count - 1).Should().NotContain(operation => operation.Item is ChangeRecordEntity);
            record.Changes.Select(change => change.Key).Should().Equal(batch.Operations.SkipLast(1).Select(operation => operation.Id));
            record.Changes.Should().OnlyContain(change => change.Kind == ChangeKind.Annotation && change.Operation == ChangeOperations.Created);
            record.Id.Should().StartWith(ChangeRecordIds.Prefix);
            record.Organization.Should().Be(Organization);
            record.PartitionKey.Should().Be(PartitionA);
            record.Project.Should().Be(Project);
            record.View.Should().Be(View);
            record.RecordKind.Should().Be(ChangeRecordEntity.Kind);
            record.Actor.Should().BeEquivalentTo(new ChangeActor { Kind = AuditActorKind.Account, Id = "user-1" });
            batch.PartitionKey.Should().Be(repository.Key(PartitionA));
        }

        batches.SelectMany(batch => ((ChangeRecordEntity)batch.Operations[^1].Item!).Changes).Should().HaveCount(150);
    }

    [Fact]
    public async Task WithoutEntries_WritesNoRecordAndPacksHundredOperations()
    {
        var (repository, batches) = CreateRepository();

        using (var plan = new BatchPlan(repository, changes: CreateContext()))
        {
            // the relation arrays: no change of the annotations themselves
            AddUnits(plan, 10, PartitionA, 150, withEntries: false);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        batches.Select(batch => batch.Operations.Count).Should().BeEquivalentTo(new[] { 100, 50 });
        batches.SelectMany(batch => batch.Operations).Should().NotContain(operation => operation.Item is ChangeRecordEntity);
    }

    [Fact]
    public async Task EveryPartition_GetsItsOwnRecord()
    {
        var (repository, batches) = CreateRepository();

        using (var plan = new BatchPlan(repository, changes: CreateContext()))
        {
            AddUnits(plan, 0, PartitionA, 3, withEntries: true);
            AddUnits(plan, 0, PartitionB, 2, withEntries: true);
            AddUnits(plan, 10, PartitionA, 4, withEntries: false);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        batches.Should().HaveCount(3);

        var records = batches
            .Select(batch => (Batch: batch, Record: batch.Operations[^1].Item as ChangeRecordEntity))
            .Where(pair => pair.Record is not null)
            .ToList();

        records.Should().HaveCount(2);
        records.Should().OnlyContain(pair => pair.Batch.PartitionKey.Equals(repository.Key(pair.Record!.PartitionKey)));
        records.Select(pair => pair.Record!.Changes.Count).Should().BeEquivalentTo(new[] { 3, 2 });
        records.Select(pair => pair.Record!.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task CommittedCallbacks_GetTheResultsOfTheirOwnOperations()
    {
        var (repository, batches) = CreateRepository();

        // the batches commit in parallel
        var etags = new ConcurrentDictionary<string, string?>();

        using (var plan = new BatchPlan(repository, changes: CreateContext()))
        {
            for (var index = 0; index < 120; index++)
            {
                var id = $"item-{index:D3}";
                plan.Add(
                    0,
                    PartitionA,
                    1_000,
                    [BatchOperation.KeepingETag(batch => batch.DeleteItem(id), etag => etags[id] = etag)],
                    () => [ChangeEntry.ForAnnotation(id, ChangeOperations.Deleted)]);
            }

            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        etags.Should().HaveCount(120);

        foreach (var batch in batches)
        {
            for (var index = 0; index < batch.Operations.Count - 1; index++)
            {
                etags[batch.Operations[index].Id!].Should().Be(FakeBatch.ETagOf(batch.Number, index));
            }
        }
    }

    [Fact]
    public async Task RecordSize_CountsInThePayloadLimit()
    {
        var (withoutRecords, plainBatches) = CreateRepository();
        var (withRecords, recordedBatches) = CreateRepository();

        // two units of exactly the payload limit together: one batch without a record, two with one
        foreach (var (repository, context) in new[] { (withoutRecords, (ChangeContext?)null), (withRecords, CreateContext()) })
        {
            using var plan = new BatchPlan(repository, changes: context);
            plan.Add(0, PartitionA, 750_000, [new BatchOperation(batch => batch.DeleteItem("a"))], () => [ChangeEntry.ForAnnotation("rst.a", ChangeOperations.Deleted)]);
            plan.Add(0, PartitionA, 750_000, [new BatchOperation(batch => batch.DeleteItem("b"))], () => [ChangeEntry.ForAnnotation("rst.b", ChangeOperations.Deleted)]);
            await plan.ExecuteAsync(TestContext.Current.CancellationToken);
        }

        plainBatches.Should().ContainSingle().Which.Operations.Should().HaveCount(2);
        recordedBatches.Should().HaveCount(2).And.OnlyContain(batch => batch.Operations.Count == 2 && batch.Operations[1].Item is ChangeRecordEntity);
    }

    // Without a context (or with a recorder that is off) the entries are never built, so a deployment without change
    // events runs none of their mapping.
    [Fact]
    public async Task WithoutAContext_NeverBuildsTheEntries()
    {
        foreach (var context in new ChangeContext?[] { null, new ChangeContext(Organization, Project, View, null, CreateRecorder(enabled: false)) })
        {
            var (repository, batches) = CreateRepository();
            var built = 0;

            using (var plan = new BatchPlan(repository, changes: context))
            {
                plan.Add(0, PartitionA, 1_000, [new BatchOperation(batch => batch.DeleteItem("a"))], () =>
                {
                    built++;
                    return [ChangeEntry.ForAnnotation("rst.a", ChangeOperations.Deleted)];
                });
                await plan.ExecuteAsync(TestContext.Current.CancellationToken);
            }

            built.Should().Be(0);
            batches.Should().ContainSingle().Which.Operations.Should().ContainSingle();
        }
    }

    [Fact]
    public void ContextOfAnotherOrganization_IsRefused()
    {
        var (repository, _) = CreateRepository();
        var context = new ChangeContext("contoso", Project, View, null, CreateRecorder(enabled: true));

        var create = () => new BatchPlan(repository, changes: context);

        create.Should().Throw<ArgumentException>();
    }

    private static ChangeRecorder CreateRecorder(bool enabled)
    {
        return new ChangeRecorder(Options.Create(new ChangeEventsOptions { Enabled = enabled }));
    }

    private static ChangeContext CreateContext()
    {
        return ChangeContext.For(CreateRecorder(enabled: true), Organization, Project, View, Actor)!;
    }

    // Units of one operation each (a delete of item-{index}), with an entry of the same key when withEntries.
    private static void AddUnits(BatchPlan plan, int wave, string partitionKey, int count, bool withEntries)
    {
        for (var index = 0; index < count; index++)
        {
            var id = $"{partitionKey}.item-{index:D3}";
            Func<IReadOnlyList<ChangeEntry>>? changes = withEntries ? () => [ChangeEntry.ForAnnotation(id, ChangeOperations.Created)] : null;
            plan.Add(wave, partitionKey, 1_000, [new BatchOperation(batch => batch.DeleteItem(id))], changes);
        }
    }

    private static (OrganizationContainer Repository, List<FakeBatch> Batches) CreateRepository()
    {
        var batches = new List<FakeBatch>();
        var container = new Mock<Container>();
        container
            .Setup(cosmos => cosmos.CreateTransactionalBatch(It.IsAny<PartitionKey>()))
            .Returns((PartitionKey partitionKey) =>
            {
                lock (batches)
                {
                    var batch = new FakeBatch(partitionKey, batches.Count);
                    batches.Add(batch);
                    return batch;
                }
            });

        return (new OrganizationContainer(Organization, container.Object), batches);
    }

    // An operation of a recorded batch: the id it addresses, or the item it creates.
    private sealed record FakeOperation(string? Id, object? Item);

    // Records the operations and answers every execution as committed, each result with an ETag of its batch and index.
    private sealed class FakeBatch(PartitionKey partitionKey, int number) : TransactionalBatch
    {
        public PartitionKey PartitionKey { get; } = partitionKey;

        public int Number { get; } = number;

        public List<FakeOperation> Operations { get; } = [];

        public static string ETagOf(int batch, int index) => $"etag-{batch}-{index}";

        public override TransactionalBatch CreateItem<T>(T item, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(null, item);

        public override TransactionalBatch CreateItemStream(Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(null, null);

        public override TransactionalBatch ReadItem(string id, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(id, null);

        public override TransactionalBatch UpsertItem<T>(T item, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(null, item);

        public override TransactionalBatch UpsertItemStream(Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(null, null);

        public override TransactionalBatch ReplaceItem<T>(string id, T item, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(id, item);

        public override TransactionalBatch ReplaceItemStream(string id, Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(id, null);

        public override TransactionalBatch DeleteItem(string id, TransactionalBatchItemRequestOptions? requestOptions = null) => Add(id, null);

        public override TransactionalBatch PatchItem(string id, IReadOnlyList<PatchOperation> patchOperations, TransactionalBatchPatchItemRequestOptions? requestOptions = null) => Add(id, null);

        public override Task<TransactionalBatchResponse> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteAsync(null, cancellationToken);
        }

        public override Task<TransactionalBatchResponse> ExecuteAsync(TransactionalBatchRequestOptions? requestOptions, CancellationToken cancellationToken = default)
        {
            var results = Enumerable.Range(0, Operations.Count).Select(index => ETagOf(Number, index)).ToList();
            return Task.FromResult<TransactionalBatchResponse>(new CommittedResponse(results));
        }

        private FakeBatch Add(string? id, object? item)
        {
            Operations.Add(new FakeOperation(id, item));
            return this;
        }
    }

    private sealed class CommittedResponse(IReadOnlyList<string> etags) : TransactionalBatchResponse
    {
        private readonly List<TransactionalBatchOperationResult> _results = etags
            .Select(etag => (TransactionalBatchOperationResult)new CommittedResult(etag))
            .ToList();

        public override HttpStatusCode StatusCode => HttpStatusCode.OK;

        public override bool IsSuccessStatusCode => true;

        public override int Count => _results.Count;

        public override TransactionalBatchOperationResult this[int index] => _results[index];

        public override IEnumerator<TransactionalBatchOperationResult> GetEnumerator()
        {
            return _results.GetEnumerator();
        }

        public override TransactionalBatchOperationResult<T> GetOperationResultAtIndex<T>(int index)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            // nothing to release
        }
    }

    private sealed class CommittedResult(string etag) : TransactionalBatchOperationResult
    {
        public override HttpStatusCode StatusCode => HttpStatusCode.OK;

        public override bool IsSuccessStatusCode => true;

        public override string ETag => etag;
    }
}
