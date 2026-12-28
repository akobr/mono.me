namespace _42.Platform.Storyteller.Api.V1.Models;

// The person lets the client app of the request write, for this long.
public record class WriteConsentApproval
{
    // The code of the request, as the client app showed it; spaces and hyphens don't matter.
    public string? Code { get; init; }

    // 1 to 168 (7 days); 24 when it is left out (WriteConsentRules).
    public int? ExpiresInHours { get; init; }
}
