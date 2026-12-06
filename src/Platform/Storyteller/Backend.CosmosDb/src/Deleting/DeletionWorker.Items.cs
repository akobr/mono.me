using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Deleting;

// How a purge removes items: a query finds pages of ids and partition keys (at most 500), they are grouped by partition
// and deleted in transactional batches of at most 100 by the full key. A batch that answers 404 (an item expired by its
// ttl, or removed meanwhile) is repeated item by item, ignoring 404; one that Cosmos DB throttles waits and is repeated.
// The counts come from the deletes, not from the queries, and the query runs again until it finds nothing. Every page and
// every batch is paced by its request charge.
public sealed partial class DeletionWorker
{
    // Deletes everything the query finds; deleted reports each partition's count after its batch.
    private async Task DeleteFoundItemsAsync(
        PurgeContext context,
        OrganizationContainer repository,
        QueryDefinition query,
        QueryRequestOptions options,
        Action<string, int> deleted,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var isFound = false;
            using var iterator = repository.Container.GetItemQueryStreamIterator(query, requestOptions: options);

            while (iterator.HasMoreResults)
            {
                using var response = await iterator.ReadNextAsync(cancellationToken);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    // No container organizations yet: nothing to delete.
                    return;
                }

                response.EnsureSuccessStatusCode();
                context.Charge(response.Headers.RequestCharge);
                var page = await JsonSerializer.DeserializeAsync<QueryPage<ItemReference>>(response.Content, _serializerOptions, cancellationToken);
                var items = (page?.Documents ?? [])
                    .Where(item => !string.IsNullOrEmpty(item.Id) && item.PartitionKey is not null)
                    .ToList();

                if (items.Count == 0)
                {
                    await KeepAliveAsync(context, cancellationToken);
                    continue;
                }

                isFound = true;

                foreach (var partition in items.GroupBy(item => item.PartitionKey!, StringComparer.Ordinal))
                {
                    foreach (var chunk in partition.Select(item => item.Id).Chunk(MaxBatchOperations))
                    {
                        await DeleteBatchAsync(
                            context,
                            repository.Container,
                            repository.Key(partition.Key),
                            chunk,
                            removed =>
                            {
                                deleted(partition.Key, removed.Count);

                                if (removed.Count > 0)
                                {
                                    context.Progressed();
                                }
                            },
                            cancellationToken);
                        await SaveProgressAsync(context, cancellationToken);
                    }
                }
            }

            if (!isFound)
            {
                return;
            }
        }
    }

    // Deletes the ids of one logical partition in one batch. Deleted hears of every delete as soon as it is done, before
    // any wait, so a cancellation never loses a count.
    private async Task DeleteBatchAsync(
        PurgeContext context,
        Container container,
        PartitionKey partitionKey,
        IReadOnlyList<string> ids,
        Action<IReadOnlyList<string>> deleted,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return;
        }

        for (var retry = 0; ; retry++)
        {
            var batch = container.CreateTransactionalBatch(partitionKey);

            foreach (var id in ids)
            {
                batch.DeleteItem(id);
            }

            using var response = await batch.ExecuteAsync(cancellationToken);
            context.Charge(response.RequestCharge);

            if (response.IsSuccessStatusCode)
            {
                deleted(ids);
                return;
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                await DeleteOneByOneAsync(context, container, partitionKey, ids, deleted, cancellationToken);
                return;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                await WaitForThrottleAsync(context, response.RetryAfter, retry, cancellationToken);
                continue;
            }

            response.ThrowIfFailed($"Deleting {ids.Count} items of the deletion {context.Job.DeletionId}");
        }
    }

    // The ids of a batch that failed with 404, one by one: a missing item is gone already.
    private async Task DeleteOneByOneAsync(
        PurgeContext context,
        Container container,
        PartitionKey partitionKey,
        IReadOnlyList<string> ids,
        Action<IReadOnlyList<string>> deleted,
        CancellationToken cancellationToken)
    {
        foreach (var id in ids)
        {
            for (var retry = 0; ; retry++)
            {
                using var response = await container.DeleteItemStreamAsync(id, partitionKey, cancellationToken: cancellationToken);
                context.Charge(response.Headers.RequestCharge);

                if (response.IsSuccessStatusCode)
                {
                    deleted([id]);
                    break;
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    break;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    await WaitForThrottleAsync(context, ReadRetryAfter(response.Headers), retry, cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();
            }
        }
    }

    // A throttled request waits as long as Cosmos DB asks (a second without an answer) and is repeated, up to
    // MaxThrottledRetries times; then the job fails and resumes after its backoff.
    private async Task WaitForThrottleAsync(PurgeContext context, TimeSpan? retryAfter, int retry, CancellationToken cancellationToken)
    {
        if (retry >= MaxThrottledRetries)
        {
            throw new PurgeThrottledException($"Cosmos DB throttled a batch of the purge {MaxThrottledRetries + 1} times in a row.");
        }

        var wait = retryAfter is { } asked && asked > TimeSpan.Zero ? asked : DefaultRetryAfter;
        _logger.LogInformation(
            "Cosmos DB throttled a batch of the purge {DeletionId}; it waits {Wait} ms ({Retry} of {MaxRetries}).",
            context.Job.DeletionId,
            wait.TotalMilliseconds,
            retry + 1,
            MaxThrottledRetries);
        await Task.Delay(wait, _timeProvider, cancellationToken);
    }

    // The values of a query in the container organizations (one partition, or the organization with its predicate).
    private async Task<List<T>> QueryValuesAsync<T>(
        PurgeContext context,
        OrganizationContainer repository,
        QueryDefinition query,
        QueryRequestOptions options,
        CancellationToken cancellationToken)
    {
        var values = new List<T>();
        using var iterator = repository.Container.GetItemQueryStreamIterator(query, requestOptions: options);

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return values;
            }

            response.EnsureSuccessStatusCode();
            context.Charge(response.Headers.RequestCharge);
            var page = await JsonSerializer.DeserializeAsync<QueryPage<T>>(response.Content, _serializerOptions, cancellationToken);
            values.AddRange(page?.Documents ?? []);
        }

        return values;
    }

    // The wait a throttled point operation asks for (x-ms-retry-after-ms).
    private static TimeSpan? ReadRetryAfter(Headers headers)
    {
        return double.TryParse(headers.Get("x-ms-retry-after-ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds)
            ? TimeSpan.FromMilliseconds(milliseconds)
            : null;
    }

    private sealed record ItemReference(string Id, string? PartitionKey);
}
