namespace _42.Platform.Storyteller.Api.V1.Models;

// What a client app that asks to write gets: the consent that holds already, or else the request that waits for the
// person. Exactly one of them.
public record class WriteConsentStatus
{
    public WriteConsent? Consent { get; init; }

    public WriteConsentRequest? Request { get; init; }
}
