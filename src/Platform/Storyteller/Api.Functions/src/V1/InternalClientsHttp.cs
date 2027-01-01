using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.ConditionalReads;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Clients;
using _42.Platform.Storyteller.Sdk.Configuring;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

using HttpRequestData = Microsoft.Azure.Functions.Worker.Http.HttpRequestData;

namespace _42.Platform.Storyteller.Api.V1;

// What sform and the admin UI take from this deployment (section Clients). Internal: no OpenApi attribute, so the route is
// in no OpenAPI document and no SDK. No machine key leaves the server: the API reads its own configuration and answers
// exactly the public settings of ClientsConfiguration.
public class InternalClientsHttp
{
    // How long a client may use an answer without asking again.
    private const string CacheControl = "private, max-age=300";

    // When a client may ask again while the own configuration has not been read: its first read takes a few seconds.
    private const string RetryAfterFirstRead = "5";

    private static readonly byte[] ClientKey = Encoding.UTF8.GetBytes(ClientsContract.Key);

    private readonly IOptionsMonitor<ClientsOptions> _options;
    private readonly IStorytellerConfigurationRefresherProvider _refreshers;
    private readonly ClientsRateLimiter _rateLimiter;
    private readonly ILogger<InternalClientsHttp> _logger;

    public InternalClientsHttp(
        IOptionsMonitor<ClientsOptions> options,
        IStorytellerConfigurationRefresherProvider refreshers,
        ClientsRateLimiter rateLimiter,
        ILogger<InternalClientsHttp> logger)
    {
        _options = options;
        _refreshers = refreshers;
        _rateLimiter = rateLimiter;
        _logger = logger;
    }

    // Anonymous for the host: the client key is no identity, and it protects nothing (ClientsContract.Key). Answered from
    // memory, without a read of the database.
    [Function(nameof(GetClientsConfiguration))]
    [MachineAllowed]
    public IActionResult GetClientsConfiguration(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Internal.V1.ClientsConfiguration)]
        HttpRequestData request)
    {
        // Before the key: guesses count too.
        if (!_rateLimiter.TryAcquire(request, out var retryAfter))
        {
            request.SetResponseHeader(HeaderNames.RetryAfter, Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture));
            return Refuse(request, StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited, "Too many requests.");
        }

        if (!HasClientKey(request))
        {
            return Refuse(request, StatusCodes.Status401Unauthorized, ErrorCodes.ClientKeyInvalid, $"The header {ClientsContract.KeyHeader} is missing or not the key of the platform's clients.");
        }

        // A new instance starts its own configuration empty and reads it a few seconds later (a deferred startup). An
        // answer before that read would be an empty object, which the clients keep (the admin UI for 5 minutes, sform for
        // an hour) as if the platform had no settings; a 503 is a failure they do not keep.
        if (IsAwaitingFirstRead())
        {
            request.SetResponseHeader(HeaderNames.RetryAfter, RetryAfterFirstRead);
            return Refuse(request, StatusCodes.Status503ServiceUnavailable, ErrorCodes.ClientsConfigurationUnavailable, "The settings of the clients have not been read yet.");
        }

        if (Read() is not { } configuration)
        {
            return Refuse(request, StatusCodes.Status503ServiceUnavailable, ErrorCodes.ClientsConfigurationUnavailable, "The settings of the clients are not valid at the moment.");
        }

        request.SetResponseHeader(HeaderNames.CacheControl, CacheControl);
        return request.OkOrNotModified(configuration, EntityTagOf(configuration));
    }

    // Exactly these settings, one by one: a member somebody adds to the section is not published until it is added here.
    private static ClientConfiguration? PublishSform(ClientOptions? options)
    {
        return options is null or { SentryDsn: null, PostHogProjectToken: null, PostHogHost: null }
            ? null
            : new ClientConfiguration
            {
                SentryDsn = options.SentryDsn?.Trim(),
                PostHogProjectToken = options.PostHogProjectToken?.Trim(),
                PostHogHost = options.PostHogHost?.Trim(),
            };
    }

    private static AdminUiClientConfiguration? PublishAdminUi(AdminUiClientOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        // A blank switch says nothing: the client uses its own value.
        bool? showNotOffered = bool.TryParse(options.ShowNotOffered, out var value) ? value : null;
        return showNotOffered is null && options is { SentryDsn: null, PostHogProjectToken: null, PostHogHost: null }
            ? null
            : new AdminUiClientConfiguration
            {
                SentryDsn = options.SentryDsn?.Trim(),
                PostHogProjectToken = options.PostHogProjectToken?.Trim(),
                PostHogHost = options.PostHogHost?.Trim(),
                ShowNotOffered = showNotOffered,
            };
    }

    private static EntityTagHeaderValue EntityTagOf(ClientsConfiguration configuration)
    {
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(configuration));
        return new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(hash.AsSpan(0, 16))}\"");
    }

    private static bool HasClientKey(HttpRequestData request)
    {
        return request.Headers.TryGetValues(ClientsContract.KeyHeader, out var values)
            && values.ToList() is [var key]
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), ClientKey);
    }

    private static ObjectResult Refuse(HttpRequestData request, int status, string errorCode, string message)
    {
        request.MarkNoStore();
        return new ObjectResult(new ErrorResponse(message) { ErrorCode = errorCode }) { StatusCode = status };
    }

    // The own configuration is on and its source holds no document yet: nothing read from the platform (Empty; the API
    // keeps no disk cache). Without the own configuration there is no source, and the app settings are the answer.
    private bool IsAwaitingFirstRead()
    {
        return _refreshers.Refreshers.Any(refresher => refresher.Status.Origin == StorytellerConfigurationOrigin.Empty);
    }

    // The current value, so a change of the own configuration applies to the next request. A document that failed the
    // validation throws until the provider has rolled it back: null then, never an answer without values, which the clients
    // would keep and which would undo a setting that is turned off.
    private ClientsConfiguration? Read()
    {
        try
        {
            var options = _options.CurrentValue;
            return new ClientsConfiguration { Sform = PublishSform(options.Sform), AdminUi = PublishAdminUi(options.AdminUi) };
        }
        catch (OptionsValidationException)
        {
            _logger.LogWarning("The settings of the clients ({Section}) are not valid, and the previous ones are being restored. The clients keep what they have meanwhile.", ClientsOptions.SectionName);
            return null;
        }
    }
}
