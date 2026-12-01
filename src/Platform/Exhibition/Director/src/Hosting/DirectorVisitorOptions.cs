namespace _42.Platform.Exhibition.Director.Hosting;

// How the Director knows a visitor: Director:Visitors. The values are those of the API's own sign-in (AuthKit), so
// the Director accepts exactly the tokens that the API accepts.
public sealed class DirectorVisitorOptions
{
    public const string SectionName = "Director:Visitors";

    // Where WorkOS publishes the keys of a client, a bare key set: it has no discovery document for this issuer.
    private const string WorkOsKeySetUrl = "https://api.workos.com/sso/jwks/";

    public VisitorMode Mode { get; set; } = VisitorMode.Token;

    // The issuer of the tokens, exactly; only a trailing slash may differ.
    public string Issuer { get; set; } = string.Empty;

    // A token must carry one of them.
    public IList<string> Audiences { get; } = [];

    // The WorkOS client, which names the key set when JwksUri does not.
    public string ClientId { get; set; } = string.Empty;

    public string JwksUri { get; set; } = string.Empty;

    // Empty when nothing names a key set.
    public string GetJwksUri()
    {
        if (!string.IsNullOrWhiteSpace(JwksUri))
        {
            return JwksUri.Trim();
        }

        return string.IsNullOrWhiteSpace(ClientId) ? string.Empty : WorkOsKeySetUrl + Uri.EscapeDataString(ClientId.Trim());
    }

    public IReadOnlyList<string> GetAudiences()
    {
        return Audiences
            .Where(audience => !string.IsNullOrWhiteSpace(audience))
            .Select(audience => audience.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    // Whether a token can be checked at all.
    public bool CanValidateTokens()
    {
        return !string.IsNullOrWhiteSpace(Issuer) && GetJwksUri().Length > 0 && GetAudiences().Count > 0;
    }
}
