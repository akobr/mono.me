using System.Collections.Generic;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// The events of one change record in its view's log (the container events): numbered FirstSequence to LastSequence in
// the order of the record's entries, each event with its sequence. Written once by the append that numbers it, never
// changed, expired by its ttl (ChangeEventsOptions.EventRetentionHours).
public record class ChangeEventSegmentEntity
{
    public const string Kind = "event-segment";

    // evs.{the GUID of the change record}: a record appended again finds its segment by the id.
    public const string IdPrefix = "evs.";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string Organization { get; init; }

    // {project}.events.{view}
    public required string PartitionKey { get; init; }

    public string RecordKind { get; init; } = Kind;

    public required string Project { get; init; }

    public required string View { get; init; }

    // The id of the change record (chg.{guid}).
    public required string RecordId { get; init; }

    public required long FirstSequence { get; init; }

    public required long LastSequence { get; init; }

    // Left out of the index: the events are read with their segment, never queried.
    public required IReadOnlyList<ChangeCloudEvent> Events { get; init; }

    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public required int TimeToLiveInSeconds { get; init; }

    public static string GetId(string recordGuid) => $"{IdPrefix}{recordGuid}";
}
