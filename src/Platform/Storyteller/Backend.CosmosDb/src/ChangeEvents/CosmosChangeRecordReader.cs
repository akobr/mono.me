using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.ChangeEvents;

// Reads parked change records back from their partition of the container organizations: one ReadMany of the ids in
// their full key. An id without an item, with an item that is not a change record (a view named "chg" has ids
// "chg.{key}" too), or with a record that cannot be read, is missing: reading it again would not make it a record.
public sealed class CosmosChangeRecordReader : IChangeRecordReader
{
    private readonly IContainerRepositoryProvider _repositories;

    public CosmosChangeRecordReader(IContainerRepositoryProvider repositories)
    {
        _repositories = repositories;
    }

    public async Task<ChangeRecordReadResult> ReadAsync(
        string organization,
        string partitionKey,
        IReadOnlyList<string> recordIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(recordIds);

        var ids = recordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();

        if (ids.Count == 0)
        {
            return new ChangeRecordReadResult([], []);
        }

        var repository = _repositories.GetOrganizationContainer(organization);
        var key = repository.Key(partitionKey);
        var items = ids.Select(id => (id, key)).ToList();

        using var response = await repository.Container.ReadManyItemsStreamAsync(items, cancellationToken: cancellationToken);
        response.EnsureSuccessStatusCode();

        var found = new Dictionary<string, ChangeRecord>(StringComparer.Ordinal);

        foreach (var item in ChangeEventJson.Documents(response.Content))
        {
            if (item.Value<string>("id") is { } id
                && id.StartsWith(ChangeRecordIds.Prefix, StringComparison.Ordinal)
                && string.Equals(item.Value<string>(nameof(ChangeRecordEntity.RecordKind)), ChangeRecordEntity.Kind, StringComparison.Ordinal)
                && TryRead(item) is { } record)
            {
                found[id] = record;
            }
        }

        var records = ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
        var missing = ids.Where(id => !found.ContainsKey(id)).ToList();
        return new ChangeRecordReadResult(records, missing);
    }

    // Null for a record whose properties do not make one (a missing time or list of changes).
    private static ChangeRecord? TryRead(JObject item)
    {
        try
        {
            return item.ToObject<ChangeRecordEntity>(ChangeEventJson.Serializer) is { Changes: not null, Time: not null } entity
                ? entity.ToRecord()
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
