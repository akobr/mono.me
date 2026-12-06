using System;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// The key the resume tokens of the watch are sealed with: core container, partition change-events, id rtk.1. Stored
// unprotected, like the signing key of Storyteller tokens: whoever reads the database reads the logs themselves.
public record class ChangeEventTokenKeyEntity
{
    public const string Partition = "change-events";
    public const string KeyId = "rtk.1";

    public string PartitionKey => Partition;

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required byte[] Key { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}
