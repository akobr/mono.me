using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Api.V1.Models;

// One agreement: its current version, where to read it, and from when this version applies.
public record class AgreementDocument
{
    // Compared as written: there is no order of versions.
    [JsonProperty(Required = Required.Always)]
    public required string Version { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required string Url { get; init; }

    // yyyy-MM-dd, when the deployment sets it.
    public string? EffectiveFrom { get; init; }
}
