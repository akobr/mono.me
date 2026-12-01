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

    // How often the log says that tokens were refused, at most.
    public static readonly TimeSpan RefusalLogInterval = TimeSpan.FromMinutes(1);

    private const string BearerScheme = "Bearer";

    private readonly VisitorMode _mode;
    private readonly VisitorTokenValidator? _validator;
    private readonly VisitorIdentity _identity;
    private readonly TimeProvider _time;
    private readonly ILogger<VisitorAuthenticator> _logger;

    // The refusals that no line of the log has counted yet, and when the last line was written.
    private readonly Lock _refusalGate = new();
    private long _refusals;
    private DateTimeOffset? _refusalLoggedAt;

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
        _time = time;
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
                ReportRefusal(result.Reason);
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

    // Why a token was refused is one word, never the token or a claim of it, and the only place that says it is the
    // log. A refusal needs no valid token, so anyone can cause one as often as the rate limit allows, and the log has a
    // daily cap: it gets one line a minute at most, with the reason of the latest refusal and how many there were
    // since the line before. The first refusal after a quiet minute is written at once.
    private void ReportRefusal(string? reason)
    {
        long refusals;

        lock (_refusalGate)
        {
            _refusals++;
            var now = _time.GetUtcNow();

            if (_refusalLoggedAt is { } loggedAt && now - loggedAt < RefusalLogInterval)
            {
                return;
            }

            refusals = _refusals;
            _refusals = 0;
            _refusalLoggedAt = now;
        }

        _logger.LogInformation("A visitor's token was refused: {Reason}. Tokens refused since the last such line: {Refusals}", reason, refusals);
    }
}
