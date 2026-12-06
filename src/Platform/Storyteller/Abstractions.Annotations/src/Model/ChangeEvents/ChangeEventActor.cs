using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// Who made a change: the reference of an AuditActor without its display name.
public record class ChangeEventActor
{
    [JsonProperty(nameof(Kind), Required = Required.Always)]
    [JsonPropertyName(nameof(Kind))]
    [System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<AuditActorKind>))]
    public required AuditActorKind Kind { get; init; }

    [JsonProperty(nameof(Id), Required = Required.Always)]
    [JsonPropertyName(nameof(Id))]
    public required string Id { get; init; }

    // The actor that acted for the account (for example the MCP server).
    [JsonProperty(nameof(Via), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Via))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Via { get; init; }

    // The client app the person used with the actor; only together with Via.
    [JsonProperty(nameof(ViaClient), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(ViaClient))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ViaClient { get; init; }
}
