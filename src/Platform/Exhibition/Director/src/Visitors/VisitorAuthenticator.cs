using System.Net.Http.Headers;

using _42.Platform.Exhibition.Director.Endpoints;
using _42.Platform.Exhibition.Director.Hosting;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace _42.Platform.Exhibition.Director.Visitors;

// Who starts a run or puts one back. Only those two routes ask: the token travels with them and with nothing else.
// Any signed-in person of the 2S Platform is a visitor; the Director does not ask whether they joined the exhibition.
internal sealed class VisitorAuthenticator
{
    public const string KeysHttpClientName = "visitor-keys";

    // How long one read of the key set may take.
    public static readonly TimeSpan KeysTimeout = TimeSpan.FromSeconds(10);

    private const string BearerScheme = "Bearer";

    private readonly VisitorMode _mode;
    private readonly VisitorTokenValidator? _validator;
    private readonly VisitorIdentity _identity;
    private readonly ILogger<VisitorAuthenticator> _logger;

    public VisitorAuthenticator(
        IOptions<DirectorVisitorOptions> options,
        VisitorIdentity identity,
        IHttpClientFactory clients,
        TimeProvider time,
        ILogger<VisitorAuthenticator> logger)
    {
        var settings = options.Value;

        _mode = settings.Mode;
        _identity = identity;
        _logger = logger;

        if (_mode == VisitorMode.Open)
        {
            _logger.LogWarning("Director:Visitors:Mode is Open: every caller may start a run, without a token. This is for a developer's machine only");
        }
        else if (settings.CanValidateTokens())
        {
            _validator = new VisitorTokenValidator(settings.Issuer.Trim(), settings.GetAudiences(), CreateKeys(settings.GetJwksUri(), clients), time);
        }
        else
        {
            // Development only: the options do not validate outside it.
            _logger.LogWarning("Director:Visitors names no issuer, key source or audience, so no token can be checked and every start of a run is refused");
        }
    }

    public async Task<VisitorResult> AuthenticateAsync(HttpContext context)
    {
        if (_mode == VisitorMode.Open)
        {
            return new VisitorResult(_identity.Open, null);
        }

        var token = ReadBearerToken(context.Request);

        if (token is null || _validator is null)
        {
            return Refuse(context);
        }

        var result = await _validator.ValidateAsync(token, context.RequestAborted);

        switch (result.Status)
        {
            case VisitorTokenStatus.Valid:
                return new VisitorResult(_identity.Of(result.Subject!), null);

            case VisitorTokenStatus.KeysUnavailable:
                _logger.LogError("The keys of the visitors' tokens could not be read, so no token can be checked");
                return new VisitorResult(null, DirectorProblems.SignInUnavailable());

            default:
                // one word, never the token or a claim of it
                _logger.LogInformation("A visitor's token was refused: {Reason}", result.Reason);
                return Refuse(context);
        }
    }

    private static VisitorResult Refuse(HttpContext context)
    {
        context.Response.Headers.WWWAuthenticate = BearerScheme;
        return new VisitorResult(null, DirectorProblems.Unauthorized());
    }

    // Exactly one Authorization header with the scheme Bearer and a token.
    private static string? ReadBearerToken(HttpRequest request)
    {
        var values = request.Headers[HeaderNames.Authorization];

        if (values.Count != 1 || !AuthenticationHeaderValue.TryParse(values[0], out var header))
        {
            return null;
        }

        return string.Equals(header.Scheme, BearerScheme, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(header.Parameter)
            ? header.Parameter
            : null;
    }

    // The key set is kept and read again as the API does it: from time to time, and when a token names a key that
    // the set does not have. The address is https, or http on the machine itself (the options check it).
    private static ConfigurationManager<JsonWebKeySet> CreateKeys(string jwksUri, IHttpClientFactory clients)
    {
        var documents = new HttpDocumentRetriever(clients.CreateClient(KeysHttpClientName))
        {
            RequireHttps = jwksUri.StartsWith(Uri.UriSchemeHttps + Uri.SchemeDelimiter, StringComparison.OrdinalIgnoreCase),
        };

        return new ConfigurationManager<JsonWebKeySet>(jwksUri, new VisitorKeySetRetriever(), documents);
    }
}
