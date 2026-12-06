using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// What caused an inherited change: { Kind: "Configuration", Key } or { Kind: "Template", TypeCode }.
public record class ChangeEventOrigin
{
    [JsonProperty(nameof(Kind), Required = Required.Always)]
    [JsonPropertyName(nameof(Kind))]
    public required ChangeOriginKind Kind { get; init; }

    // Configuration: the annotation key of the written configuration.
    [JsonProperty(nameof(Key), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(Key))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; init; }

    // Template: the type code of the written template.
    [JsonProperty(nameof(TypeCode), NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName(nameof(TypeCode))]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeCode { get; init; }
}
