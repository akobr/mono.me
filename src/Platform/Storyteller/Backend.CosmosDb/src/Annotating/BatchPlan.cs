using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Annotating;

// Writes grouped into transactional batches. A unit is the operations of one annotation and its items, always in
// one partition; units run in waves (ascending), and within a wave every partition gets its own batches of at most
// 100 operations and about 1.5 MB of payload (Cosmos rejects a batch above 2 MB). A failed batch stops the plan: the state stays valid because the waves run from the deepest
// descendants to the root (deletes) or from the roots to the descendants (creates and restores).
// With a change context (change events on), a unit may carry the change entries of its keys, and a batch whose units
// have entries gets one change record of them as its last operation: the packing keeps an operation and the record's
// size free for it (99 + 1). A unit is never split, so every entry commits with its record. A batch without entries
// (the relation arrays) gets no record and is packed as without a context. A batch that the record alone pushes above
// the request limit (413) runs again without it and its record follows on its own, so the feature never refuses a write
// that fits without it.
internal sealed class BatchPlan : IDisposable
{
    private const int MaxOperationsPerBatch = 100;

    // below the 2 MB request limit of a transactional batch, with room for the operation headers and estimates
    private const long MaxPayloadBytesPerBatch = 1_500_000;
    private const int DefaultMaxParallelBatches = 8;

    // the organization of every unit: a unit keeps the partition key value, the batch gets the full key of both levels
    private readonly OrganizationContainer _repository;
    private readonly int _maxParallelBatches;
    private readonly ChangeContext? _changes;
    private readonly List<Unit> _units = [];
    private readonly List<IDisposable> _resources = [];

    // maxParallelBatches: the batches of a wave that run at once; a bulk write runs fewer, to leave throughput to the API.
    // changes: the context of the change records, in the organization of the repository; none (or one of a recorder
    // that is off) writes no records and packs as before change events.
    public BatchPlan(OrganizationContainer repository, int maxParallelBatches = DefaultMaxParallelBatches, ChangeContext? changes = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallelBatches, 1);

        if (changes is not null && !string.Equals(changes.Organization, repository.Organization, StringComparison.Ordinal))
        {
            throw new ArgumentException("The change records of a plan belong to the organization of its batches.", nameof(changes));
        }

        _repository = repository;
        _maxParallelBatches = maxParallelBatches;
        _changes = changes is { Recorder.IsEnabled: true } ? changes : null;
    }

    public bool IsEmpty => _units.All(unit => unit.Operations.Count == 0);

    // payloadBytes: the estimated size of the documents the operations send
    public void Add(int wave, string partitionKey, long payloadBytes, params Action<TransactionalBatch>[] operations)
    {
        Add(wave, partitionKey, payloadBytes, operations.Select(operation => new BatchOperation(operation)));
    }

    // changes: builds the change entries of the unit's keys, recorded with the unit's batch; it runs only with a change
    // context, so a plan without one never builds an entry
    public void Add(
        int wave,
        string partitionKey,
        long payloadBytes,
        IEnumerable<Action<TransactionalBatch>> operations,
        Func<IReadOnlyList<ChangeEntry>>? changes = null)
    {
        Add(wave, partitionKey, payloadBytes, operations.Select(operation => new BatchOperation(operation)), changes);
    }

    public void Add(int wave, string partitionKey, long payloadBytes, params BatchOperation[] operations)
    {
        Add(wave, partitionKey, payloadBytes, (IEnumerable<BatchOperation>)operations);
    }

    public void Add(
        int wave,
        string partitionKey,
        long payloadBytes,
        IEnumerable<BatchOperation> operations,
        Func<IReadOnlyList<ChangeEntry>>? changes = null)
    {
        List<ChangeEntry> entries = _changes is null || changes is null ? [] : changes().ToList();
        var entryBytes = entries.Sum(entry => _changes!.Recorder.EstimateEntryBytes(entry));
        _units.Add(new Unit(wave, partitionKey, operations.ToList(), payloadBytes, entries, entryBytes));
    }

    // A stream handed to a batch must stay open until the batch is executed.
    public MemoryStream Keep(MemoryStream stream)
    {
        _resources.Add(stream);
        return stream;
    }

    // A cancellation stops the plan before its next batch; the batches that committed stay.
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        using var throttler = new SemaphoreSlim(_maxParallelBatches);

        foreach (var wave in _units.Where(unit => unit.Operations.Count > 0).GroupBy(unit => unit.Wave).OrderBy(group => group.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batches = new List<PackedBatch>();

            foreach (var partition in wave.GroupBy(unit => unit.PartitionKey, StringComparer.Ordinal))
            {
                var current = new PackedBatch(partition.Key);

                // the size of the partition's record without entries, measured once a unit has entries
                long? envelopeBytes = null;

                // a unit is never split: a unit above a limit gets a batch of its own
                foreach (var unit in partition)
                {
                    if (unit.Changes.Count > 0)
                    {
                        envelopeBytes ??= _changes!.EstimateEnvelopeBytes(partition.Key);
                    }

                    if (current.Operations.Count > 0 && !current.Fits(unit, envelopeBytes ?? 0))
                    {
                        batches.Add(current);
                        current = new PackedBatch(partition.Key);
                    }

                    current.Add(unit);
                }

                if (current.Operations.Count > 0)
                {
                    batches.Add(current);
                }
            }

            await Task.WhenAll(batches.Select(batch => ExecuteBatchAsync(batch, throttler, cancellationToken)));
        }
    }

    public void Dispose()
    {
        foreach (var resource in _resources)
        {
            resource.Dispose();
        }

        _resources.Clear();
    }

    private async Task ExecuteBatchAsync(PackedBatch packed, SemaphoreSlim throttler, CancellationToken cancellationToken)
    {
        await throttler.WaitAsync(cancellationToken);

        try
        {
            var partitionKey = packed.PartitionKey;

            // the record of the batch's entries is its last operation, so the results of the units' operations keep
            // their indexes; it is created now, so its time is the time of the batch
            var record = _changes?.CreateRecord(partitionKey, packed.Changes);

            if (record is null)
            {
                using var response = await ExecuteAsync(partitionKey, packed.Operations, replay: false, cancellationToken);
                Complete(partitionKey, packed.Operations, response);
                return;
            }

            var recorder = _changes!.Recorder;
            List<BatchOperation> operations = [.. packed.Operations, new BatchOperation(target => recorder.Add(target, record))];

            using (var response = await ExecuteAsync(partitionKey, operations, replay: false, cancellationToken))
            {
                if (response.StatusCode != HttpStatusCode.RequestEntityTooLarge)
                {
                    Complete(partitionKey, operations, response);
                    return;
                }
            }

            // above the request limit with the record: the same batch without it, then the record on its own (a failure
            // of that write loses only the events); a batch too large even without the record refuses the write below
            using (var response = await ExecuteAsync(partitionKey, packed.Operations, replay: true, cancellationToken))
            {
                Complete(partitionKey, packed.Operations, response);
            }

            await recorder.TryWriteAsync(_repository, record, cancellationToken);
        }
        finally
        {
            throttler.Release();
        }
    }

    // replay: the operations ran in a batch already, so the streams they hand to it are read from their start again
    // (each stream belongs to one operation of this batch, which no other batch reads).
    private async Task<TransactionalBatchResponse> ExecuteAsync(
        string partitionKey,
        List<BatchOperation> operations,
        bool replay,
        CancellationToken cancellationToken)
    {
        var batch = _repository.Container.CreateTransactionalBatch(_repository.Key(partitionKey));
        var target = replay ? new RewindingBatch(batch) : batch;

        foreach (var operation in operations)
        {
            operation.Apply(target);
        }

        return await batch.ExecuteAsync(cancellationToken);
    }

    // Hands the results of a committed batch to its operations, or throws the failure of the batch.
    private static void Complete(string partitionKey, List<BatchOperation> operations, TransactionalBatchResponse response)
    {
        if (response.IsSuccessStatusCode)
        {
            // the results come in the order of the operations, one each: a result paired with another operation
            // would hand on the wrong ETag
            if (response.Count != operations.Count)
            {
                throw new InvalidOperationException(
                    $"A transactional batch in partition '{partitionKey}' answered {response.Count} results for {operations.Count} operations.");
            }

            for (var index = 0; index < operations.Count; index++)
            {
                operations[index].Committed?.Invoke(response[index]);
            }

            return;
        }

        // an item larger than Cosmos DB stores (2 MB): the content of the write, not a failure of the store
        if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
        {
            throw new InvalidInputException(
                "The annotation is larger than the store keeps; write less content.",
                ErrorCodes.BodyTooLarge);
        }

        if (response.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
        {
            throw new AnnotationConcurrencyException(
                $"A concurrent change in partition '{partitionKey}' stopped the write ({(int)response.StatusCode}).");
        }

        throw new CosmosRequestFailedException(
            $"A transactional batch in partition '{partitionKey}' failed: {response.ErrorMessage}",
            response.StatusCode,
            response.ActivityId,
            response.RequestCharge,
            response.StatusCode == HttpStatusCode.TooManyRequests ? response.RetryAfter : null);
    }

    // Changes: the unit's change entries (none without a change context), ChangeBytes their size in a record.
    private sealed record Unit(
        int Wave,
        string PartitionKey,
        List<BatchOperation> Operations,
        long PayloadBytes,
        List<ChangeEntry> Changes,
        long ChangeBytes);

    // The units packed into one batch of a partition, with the entries of its change record.
    private sealed class PackedBatch
    {
        private long _payloadBytes;
        private long _changeBytes;

        public PackedBatch(string partitionKey)
        {
            PartitionKey = partitionKey;
        }

        public string PartitionKey { get; }

        public List<BatchOperation> Operations { get; } = [];

        public List<ChangeEntry> Changes { get; } = [];

        // Whether the unit fits beside the units packed already, with the record the batch then needs: one operation
        // and its size, when any of its units has entries. Without entries the limits are the plain ones.
        public bool Fits(Unit unit, long envelopeBytes)
        {
            var hasRecord = Changes.Count + unit.Changes.Count > 0;
            var recordOperations = hasRecord ? 1 : 0;
            var recordBytes = hasRecord ? envelopeBytes + _changeBytes + unit.ChangeBytes : 0;

            return Operations.Count + unit.Operations.Count + recordOperations <= MaxOperationsPerBatch
                   && _payloadBytes + unit.PayloadBytes + recordBytes <= MaxPayloadBytesPerBatch;
        }

        public void Add(Unit unit)
        {
            Operations.AddRange(unit.Operations);
            Changes.AddRange(unit.Changes);
            _payloadBytes += unit.PayloadBytes;
            _changeBytes += unit.ChangeBytes;
        }
    }
}
