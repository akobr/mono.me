using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Entities.ChangeEvents;

namespace _42.Platform.Storyteller.ChangeEvents;

// The change records among the documents of the change feed of organizations (spec 424-49, section 4). The feed hands
// over every write of the container (annotations, cache fills, audits, usage), and only an item with RecordKind "change"
// and an id "chg." is a record: a view named "chg" has ids "chg.{key}" too. Anything else is skipped without building a
// model.
public static class ChangeRecordDocuments
{
    // The record as Cosmos DB stores it: the names as they are, the enums by their names.
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static bool IsChangeRecord(JsonElement document)
    {
        return document.ValueKind == JsonValueKind.Object
               && document.TryGetProperty(nameof(ChangeRecordEntity.RecordKind), out var kind)
               && kind.ValueKind == JsonValueKind.String
               && kind.ValueEquals(ChangeRecordEntity.Kind)
               && document.TryGetProperty("id", out var id)
               && id.ValueKind == JsonValueKind.String
               && id.GetString() is { } text
               && text.StartsWith(ChangeRecordIds.Prefix, StringComparison.Ordinal);
    }

    // False for a document that is not a change record; throws (JsonException, FormatException for its time) for a
    // record that cannot be read.
    public static bool TryRead(JsonElement document, [NotNullWhen(true)] out ChangeRecord? record)
    {
        record = null;

        if (!IsChangeRecord(document))
        {
            return false;
        }

        var entity = document.Deserialize<ChangeRecordEntity>(Options)
                     ?? throw new JsonException("A change record is null.");

        // the serializer reads a null into a required string; the entries are checked by the processor
        if (entity.Time is null)
        {
            throw new JsonException($"The change record {entity.Id} has no time.");
        }

        record = entity.ToRecord();
        return true;
    }

    // The records of the documents in their order. A document that is a record but cannot be read, whatever the reason,
    // is handed to onUnreadable (with its id) and left out: reading it again would fail again, and a batch that throws is
    // read again forever, holding back the change feed of its whole lease.
    public static IReadOnlyList<ChangeRecord> Read(IEnumerable<JsonElement> documents, Action<string?, Exception>? onUnreadable = null)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var records = new List<ChangeRecord>();

        foreach (var document in documents)
        {
            try
            {
                if (TryRead(document, out var record))
                {
                    records.Add(record);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                onUnreadable?.Invoke(document.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null, exception);
            }
        }

        return records;
    }
}
