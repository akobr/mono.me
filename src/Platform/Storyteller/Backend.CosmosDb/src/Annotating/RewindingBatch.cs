using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Annotating;

// A batch that hands every stream to the inner batch from its start: the operations of a batch plan run again after
// their first batch read their streams (BatchPlan's replay without the change record). Everything else is forwarded.
internal sealed class RewindingBatch(TransactionalBatch inner) : TransactionalBatch
{
    public override TransactionalBatch CreateItem<T>(T item, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.CreateItem(item, requestOptions);
        return this;
    }

    public override TransactionalBatch CreateItemStream(Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.CreateItemStream(Rewind(streamPayload), requestOptions);
        return this;
    }

    public override TransactionalBatch ReadItem(string id, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.ReadItem(id, requestOptions);
        return this;
    }

    public override TransactionalBatch UpsertItem<T>(T item, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.UpsertItem(item, requestOptions);
        return this;
    }

    public override TransactionalBatch UpsertItemStream(Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.UpsertItemStream(Rewind(streamPayload), requestOptions);
        return this;
    }

    public override TransactionalBatch ReplaceItem<T>(string id, T item, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.ReplaceItem(id, item, requestOptions);
        return this;
    }

    public override TransactionalBatch ReplaceItemStream(string id, Stream streamPayload, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.ReplaceItemStream(id, Rewind(streamPayload), requestOptions);
        return this;
    }

    public override TransactionalBatch DeleteItem(string id, TransactionalBatchItemRequestOptions? requestOptions = null)
    {
        inner.DeleteItem(id, requestOptions);
        return this;
    }

    public override TransactionalBatch PatchItem(string id, IReadOnlyList<PatchOperation> patchOperations, TransactionalBatchPatchItemRequestOptions? requestOptions = null)
    {
        inner.PatchItem(id, patchOperations, requestOptions);
        return this;
    }

    public override Task<TransactionalBatchResponse> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        return inner.ExecuteAsync(cancellationToken);
    }

    public override Task<TransactionalBatchResponse> ExecuteAsync(TransactionalBatchRequestOptions? requestOptions, CancellationToken cancellationToken = default)
    {
        return inner.ExecuteAsync(requestOptions, cancellationToken);
    }

    private static Stream Rewind(Stream stream)
    {
        stream.Position = 0;
        return stream;
    }
}
