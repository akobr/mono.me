namespace _42.Platform.Storyteller.Api.V1.Models;

// The code of a request, as the client app showed it; spaces and hyphens don't matter.
public record class WriteConsentLookup
{
    public string? Code { get; init; }
}
