using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// The data of a change event: what happened to the subject, never its content. No value, ciphertext, wrapped key,
// length, recipient, calculated document or display name belongs here. Properties are PascalCase, as in the API.
public record class ChangeEventData
{
    // Annotations: Created, Recreated, Updated, Deleted, Restored, Purged; configurations: Written, Patched, Cleared,
    // Deleted, Restored, Imported, Invalidated; key/values: Created, Updated, Reprotected, Deleted, Restored, Purged.
    // An open set: clients ignore the operations they do not know.
    [JsonProperty(nameof(Operation), Required = Required.Always)]
    [JsonPropertyName(nameof(Operation))]
    public required string Operation { get; init; }

    [JsonProperty(nameof(Cause), Required = Required.Always)]
    [JsonPropertyName(nameof(Cause))]
    public required ChangeCause Cause { get; init; }

    // The version written (a clear names the archived one); absent when there is none.
    [JsonProperty(nameof(Version), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Version))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ulong? Version { get; init; }

    // Key/values: the protection level of the pair.
    [JsonProperty(nameof(Protection), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Protection))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<KeyValueProtection>))]
    public KeyValueProtection? Protection { get; init; }

    // Inherited changes: what caused the invalidation.
    [JsonProperty(nameof(Origin), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Origin))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChangeEventOrigin? Origin { get; init; }

    // Annotation deletes and restores, and their configuration entries: the deletion the node belongs to.
    [JsonProperty(nameof(DeletionId), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(DeletionId))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeletionId { get; init; }

    // Who made the change, when the write knows it.
    [JsonProperty(nameof(Actor), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Actor))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChangeEventActor? Actor { get; init; }
}
