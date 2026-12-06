using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Deleting;

// Reads of access points (core, partition access) for the deletion: several points in one ReadMany, with their ETags.
internal static class AccessPointDocuments
{
    private const int ReadManyChunkSize = 1_000;

    public static string GetId(string key) => $"{AccessPointEntity.IdPrefix}{key}";

    // The stub a purge leaves until its ttl frees the name: the target is gone, but its name is not free yet.
    public static bool IsStub(this AccessPointEntity entity) => entity.Deletion?.PurgedAt is not null;

    // The points of the keys that exist, by key; a missing point is left out.
    public static async Task<Dictionary<string, StoredAccessPoint>> ReadManyAsync(
        Container core,
        IEnumerable<string> keys,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken)
    {
        var points = new Dictionary<string, StoredAccessPoint>(StringComparer.Ordinal);
        var partitionKey = new PartitionKey(AccessPointEntity.Partition);
        var items = keys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .Select(key => (GetId(key), partitionKey))
            .ToList();

        foreach (var chunk in items.Chunk(ReadManyChunkSize))
        {
            using var response = await core.ReadManyItemsStreamAsync(chunk, cancellationToken: cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(response.Content, cancellationToken: cancellationToken);

            if (!document.RootElement.TryGetProperty("Documents", out var documents))
            {
                continue;
            }

            foreach (var item in documents.EnumerateArray())
            {
                var entity = item.Deserialize<AccessPointEntity>(serializerOptions);

                if (entity is null)
                {
                    continue;
                }

                var eTag = item.TryGetProperty("_etag", out var value) ? value.GetString() : null;
                points[entity.Key] = new StoredAccessPoint(entity, eTag ?? string.Empty);
            }
        }

        return points;
    }
}
