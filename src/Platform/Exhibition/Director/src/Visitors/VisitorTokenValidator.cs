using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Exhibition.Director.Visitors;

// Checks the access token of a visitor by the rules of the API itself (AuthKitTokenSource and
// AuthKitBearerTokenValidator of Access.AuthKit), so the Director accepts what the API accepts and nothing more:
// RS256 only, a clock skew of 30 seconds, exp required, the exact issuer (only a trailing slash may differ), one of
// the audiences, a subject that starts with user_, and no top-level act in the payload, whatever its value (a WorkOS
// impersonation). The time is the service's clock.
//
// A token is never logged, kept or sent on. Of a refused one, the log has one word, in one line a minute at most
// (VisitorAuthenticator).
internal sealed class VisitorTokenValidator
{
    private const string UserIdPrefix = "user_";
    private const string ActorClaim = "act";

    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    private readonly JsonWebTokenHandler _handler = new();
    private readonly string _issuer;
    private readonly IReadOnlyCollection<string> _audiences;
    private readonly IConfigurationManager<JsonWebKeySet> _keys;
    private readonly TimeProvider _time;

    public VisitorTokenValidator(string issuer, IReadOnlyCollection<string> audiences, IConfigurationManager<JsonWebKeySet> keys, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentNullException.ThrowIfNull(audiences);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(time);

        if (audiences.Count == 0)
        {
            // without one, the token of any WorkOS application of the environment would pass
            throw new ArgumentException("A visitor's token is checked against at least one audience.", nameof(audiences));
        }

        _issuer = issuer;
        _audiences = audiences;
        _keys = keys;
        _time = time;
    }

    // The WorkOS docs show issuers both with and without the trailing slash.
    public static bool IssuerMatches(string? issuer, string expected)
    {
        return issuer is not null
            && string.Equals(TrimSlash(issuer), TrimSlash(expected), StringComparison.Ordinal);

        static string TrimSlash(string value)
        {
            return value.EndsWith('/') ? value[..^1] : value;
        }
    }

    public async Task<VisitorTokenResult> ValidateAsync(string rawToken, CancellationToken cancellationToken)
    {
        // A token of another issuer is not a visitor's: no keys are read for it.
        if (!IssuerMatches(TryReadIssuer(rawToken), _issuer))
        {
            return VisitorTokenResult.Refused("AnotherIssuer");
        }

        JsonWebKeySet keySet;

        try
        {
            // The manager keeps the key set and reads it again from time to time.
            keySet = await _keys.GetConfigurationAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException or IOException or OperationCanceledException or ArgumentException)
        {
            return VisitorTokenResult.KeysUnavailable;
        }

        var parameters = new TokenValidationParameters
        {
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKeys = keySet.GetSigningKeys(),
            IssuerValidator = (issuer, _, _) => IssuerMatches(issuer, _issuer)
                ? issuer
                : throw new SecurityTokenInvalidIssuerException("The token is of another issuer."),
            ValidateAudience = true,
            ValidAudiences = _audiences,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            LifetimeValidator = IsInTime,
            ClockSkew = ClockSkew,
        };

        var result = await _handler.ValidateTokenAsync(rawToken, parameters);

        if (!result.IsValid)
        {
            if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                // A new key of the issuer: the next request reads the key set again (the manager limits how often).
                _keys.RequestRefresh();
            }

            return VisitorTokenResult.Refused(result.Exception?.GetType().Name ?? "Invalid");
        }

        if (result.SecurityToken is not JsonWebToken token)
        {
            return VisitorTokenResult.Refused("NotAJsonWebToken");
        }

        // A token of a person carries a WorkOS user id. With a custom domain a machine's token can share the issuer.
        if (token.Subject is not { } subject || !subject.StartsWith(UserIdPrefix, StringComparison.Ordinal))
        {
            return VisitorTokenResult.Refused("NotAUser");
        }

        // A WorkOS impersonation: somebody of the dashboard is signed in as the user. The API refuses such a session,
        // and so does the Director.
        if (HasActor(token))
        {
            return VisitorTokenResult.Refused("Impersonation");
        }

        return VisitorTokenResult.Valid(subject);
    }

    // Unverified; it only tells a visitor's token from one of another issuer. Null when the token cannot be read.
    private static string? TryReadIssuer(string rawToken)
    {
        var handler = new JsonWebTokenHandler();

        if (string.IsNullOrWhiteSpace(rawToken) || !handler.CanReadToken(rawToken))
        {
            return null;
        }

        try
        {
            return handler.ReadJsonWebToken(rawToken).Issuer;
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityTokenException)
        {
            return null;
        }
    }

    // A top-level act member of the validated payload, whatever its value. The claims miss some shapes ("act": []
    // gives no claim), and of a member that is there twice only the last one counts. So the payload itself is read
    // too, and either look is enough to refuse. A payload that cannot be read is refused.
    private static bool HasActor(JsonWebToken token)
    {
        if (token.TryGetPayloadValue<object>(ActorClaim, out _))
        {
            return true;
        }

        try
        {
            using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(token.EncodedPayload));

            return payload.RootElement.ValueKind != JsonValueKind.Object
                || payload.RootElement.EnumerateObject().Any(member => member.NameEquals(ActorClaim));
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            return true;
        }
    }

    // The rules of the library's own check, on the clock of the service: exp is required, and both ends of the
    // lifetime give the skew.
    private bool IsInTime(DateTime? notBefore, DateTime? expires, SecurityToken token, TokenValidationParameters parameters)
    {
        if (expires is not { } end)
        {
            return false;
        }

        var now = _time.GetUtcNow().UtcDateTime;

        if (notBefore is { } start && (start > end || start > now + parameters.ClockSkew))
        {
            return false;
        }

        return end >= now - parameters.ClockSkew;
    }
}
