using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// The head of a view's change event log in the container events: the last sequence given out. Every append moves it in
// the batch of its segments, conditioned on its ETag, so the numbers are given out once and without gaps. No ttl: the
// head outlives the segments, so the numbering never starts again.
public record class ChangeEventHeadEntity
{
    public const string Kind = "event-head";
    public const string HeadId = "evh";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public string Id { get; init; } = HeadId;

    public required string Organization { get; init; }

    // {project}.events.{view}
    public required string PartitionKey { get; init; }

    public string RecordKind { get; init; } = Kind;

    public required string Project { get; init; }

    public required string View { get; init; }

    public required long LastSequence { get; init; }
}
