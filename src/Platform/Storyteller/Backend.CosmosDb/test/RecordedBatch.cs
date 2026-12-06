using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// A transactional batch as the StorageInterceptor saw it. Start and End are numbers of one sequence shared by all
// batches of the interceptor, taken right before and right after the execution.
public sealed class RecordedBatch(PartitionKey partitionKey)
{
    private readonly List<RecordedOperation> _operations = [];

    public PartitionKey PartitionKey { get; } = partitionKey;

    public IReadOnlyList<RecordedOperation> Operations => _operations;

    public int Start { get; internal set; }

    public int End { get; internal set; }

    public HttpStatusCode StatusCode { get; internal set; }

    // The wait the response asks for when BeforeBatch fails the batch with 429; the hook sets it.
    public TimeSpan? RetryAfter { get; set; }

    // the cache invalidation patches items and does nothing else, besides the change record of the patched keys
    public bool IsInvalidation => _operations.Any(operation => operation.Kind == BatchOperationKind.Patch)
                                  && _operations.All(operation => operation.Kind == BatchOperationKind.Patch || operation.IsChangeRecord);

    // The operations of the write itself, without its change record.
    public IReadOnlyList<RecordedOperation> Writes => _operations.Where(operation => !operation.IsChangeRecord).ToList();

    public bool HasChangeRecord => _operations.Any(operation => operation.IsChangeRecord);

    public bool Contains(BatchOperationKind kind, string id)
    {
        return _operations.Any(operation => operation.Kind == kind && operation.Id == id);
    }

    internal void Add(BatchOperationKind kind, string id, TransactionalBatchItemRequestOptions requestOptions, bool isChangeRecord = false)
    {
        _operations.Add(new RecordedOperation(kind, id, requestOptions?.IfMatchEtag) { IsChangeRecord = isChangeRecord });
    }
}
