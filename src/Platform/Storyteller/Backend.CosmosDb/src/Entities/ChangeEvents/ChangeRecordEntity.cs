using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.KeyValues;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// One change record in the container organizations, in the partition of its change, which writes it in the same
// transactional batch. Nothing updates or deletes it; it expires by ttl. Its properties keep it out of every listing:
// no ViewName, AnnotationType, Content, Status or Entries, and the id prefix chg. (ChangeRecordIds).
public record class ChangeRecordEntity
{
    // RecordKind of a change record, which the change-feed consumer looks for.
    public const string Kind = "change";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    // The organization of the record: the first level of the hierarchical partition key of the container organizations.
    public required string Organization { get; init; }

    public required string PartitionKey { get; init; }

    public string RecordKind { get; init; } = Kind;

    public required string Project { get; init; }

    public required string View { get; init; }

    // ISO 8601 in UTC with seven fractional digits, so the string order is the time order.
    public required string Time { get; init; }

    public ChangeActor? Actor { get; init; }

    public ChangeOrigin? Origin { get; init; }

    // Left out of the index: the records are read whole by the consumer, never queried by their entries.
    public required IReadOnlyList<ChangeEntry> Changes { get; init; }

    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public required int TimeToLiveInSeconds { get; init; }

    public static ChangeRecordEntity FromRecord(ChangeRecord record, string partitionKey, int timeToLiveInSeconds)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);

        return new ChangeRecordEntity
        {
            Id = record.Id,
            Organization = record.Organization,
            PartitionKey = partitionKey,
            Project = record.Project,
            View = record.View,
            Time = KeyValueAuditEntity.FormatTime(record.Time),
            Actor = record.Actor,
            Origin = record.Origin,
            Changes = record.Changes,
            TimeToLiveInSeconds = timeToLiveInSeconds,
        };
    }

    public ChangeRecord ToRecord() => new()
    {
        Id = Id,
        Organization = Organization,
        PartitionKey = PartitionKey,
        Project = Project,
        View = View,
        Time = DateTimeOffset.Parse(Time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
        Actor = Actor,
        Origin = Origin,
        Changes = Changes,
    };
}
