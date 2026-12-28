namespace _42.Platform.Storyteller.Accessing;

// "This app may write in this project for me, until this time." It lifts only the restriction ReadOnlyWithoutConsent;
// the role of the person decides every write as before.
public sealed record WriteConsent
{
    public required string Id { get; init; }

    public required WriteConsentParty Party { get; init; }

    public required DateTimeOffset GivenAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
