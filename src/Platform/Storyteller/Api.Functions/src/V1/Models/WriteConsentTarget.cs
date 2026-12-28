namespace _42.Platform.Storyteller.Api.V1.Models;

// The project a client app asks to write in.
public record class WriteConsentTarget
{
    public string? Organization { get; init; }

    public string? Project { get; init; }
}
