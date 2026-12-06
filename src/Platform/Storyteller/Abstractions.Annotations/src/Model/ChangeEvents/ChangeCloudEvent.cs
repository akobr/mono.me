using System;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// One change event as a CloudEvent 1.0 in the structured JSON format. Every channel (the watch, webhooks, Event Grid) and
// the stored log carry this one model: the API writes it with System.Text.Json, the OpenAPI document and the Cosmos
// serializer read the Newtonsoft attributes, so every name is set for both. The attributes have the lower-case names of
// the CloudEvents specification; data has only metadata, never a value or any content.
public record class ChangeCloudEvent
{
    public const string CurrentSpecVersion = "1.0";

    public const string JsonDataContentType = "application/json";

    // The media type of one event, and of a list of them.
    public const string ContentType = "application/cloudevents+json";

    public const string BatchContentType = "application/cloudevents-batch+json";

    [JsonProperty("specversion", Required = Required.Always)]
    [JsonPropertyName("specversion")]
    public string SpecVersion { get; init; } = CurrentSpecVersion;

    // {record}-{index}: the GUID of the change record and the change's index in it, the same for every duplicate.
    [JsonProperty("id", Required = Required.Always)]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    // /organizations/{organization}/projects/{project}/views/{view}
    [JsonProperty("source", Required = Required.Always)]
    [JsonPropertyName("source")]
    public required string Source { get; init; }

    // net.42for.storyteller.{kind}.{change}; an open list, clients ignore the types they do not know.
    [JsonProperty("type", Required = Required.Always)]
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    // The annotation key (annotations, configurations) or the key of the pair (key/values).
    [JsonProperty("subject", Required = Required.Always)]
    [JsonPropertyName("subject")]
    public required string Subject { get; init; }

    // The time of the change record, in UTC.
    [JsonProperty("time", Required = Required.Always)]
    [JsonPropertyName("time")]
    public required DateTimeOffset Time { get; init; }

    [JsonProperty("datacontenttype", Required = Required.Always)]
    [JsonPropertyName("datacontenttype")]
    public string DataContentType { get; init; } = JsonDataContentType;

    // The number of the event in its view's log, 20 zero-padded digits; null until the event is in the log.
    [JsonProperty("sequence", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("sequence")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sequence { get; init; }

    [JsonProperty("data", Required = Required.Always)]
    [JsonPropertyName("data")]
    public required ChangeEventData Data { get; init; }
}
