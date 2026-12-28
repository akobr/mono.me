namespace _42.Platform.Storyteller.Accessing;

// A client app asks its person to let it write in a project. The code connects the app the person talks to with what
// they approve; it is no secret, because only a direct call of the same account can use it.
public sealed record WriteConsentRequest
{
    public required string Code { get; init; }

    public required WriteConsentParty Party { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
