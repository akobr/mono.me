using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Api.V1.Models;

// A client app may write in a project for the person until ExpiresAt. The app is only its client id: the names client apps
// give themselves are no identity.
public record class WriteConsent
{
    [JsonProperty(Required = Required.Always)]
    public required string Id { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required string Organization { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required string Project { get; init; }

    // The actor the app acts through, such as mcp.
    [JsonProperty(Required = Required.Always)]
    public required string ActorId { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required string ClientId { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required DateTimeOffset GivenAt { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required DateTimeOffset ExpiresAt { get; init; }
}
