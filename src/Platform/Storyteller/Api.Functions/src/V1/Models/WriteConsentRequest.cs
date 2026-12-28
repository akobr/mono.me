using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Api.V1.Models;

// A client app waits until ExpiresAt for the person to let it write in a project. The app shows the person the code, and
// the person approves the code in a direct call.
public record class WriteConsentRequest
{
    [JsonProperty(Required = Required.Always)]
    public required string Code { get; init; }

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
    public required DateTimeOffset ExpiresAt { get; init; }
}
