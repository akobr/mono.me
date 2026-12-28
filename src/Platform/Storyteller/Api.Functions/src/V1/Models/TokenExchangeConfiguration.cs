namespace _42.Platform.Storyteller.Api.V1.Models;

// The user token exchange of the deployment (Auth:TokenExchange): whether actors such as the MCP server may exchange
// user tokens at v1/access/token. Which actors may is not published.
public record class TokenExchangeConfiguration
{
    public required bool Enabled { get; init; }

    // Whether a person can let a client app write (ActorRestrictions.ReadOnlyWithoutConsent for some actor, without
    // ReadOnly next to it). Where it is false, the admin UI offers no write consents.
    public bool WriteConsents { get; init; }
}
