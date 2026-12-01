using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// Whether the stage is live, which decides the speed of the reads: a run is on stage or the Director is putting its
// catalog back, or either ended less than a minute ago. The Director says so in the member "live" of its
// GET /api/stage. A request never waits for that answer: it takes what the last answer said and, when that is older
// than five seconds, starts the next question in the background. So the Director is asked at most once in five
// seconds, and only while somebody uses the application. Without the address, or while the Director does not answer in
// two seconds, the stage is not live.
public sealed class StageWatch
{
    // The HttpClient of the question: one try, no retries, and nothing in the log per request.
    public const string ClientName = "exhibition-stage";

    public static readonly TimeSpan AskInterval = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(2);

    // The stage with a run and its steps is a few kilobytes. A longer answer is not the Director's.
    internal const int MaxAnswerBytes = 256 * 1024;

    private const string StagePath = "/api/stage";
    private const string LiveMember = "live";

    private readonly Lock _gate = new();
    private readonly IHttpClientFactory _clients;
    private readonly TimeProvider _time;
    private readonly ILogger<StageWatch> _logger;
    private readonly bool _alwaysLive;
    private readonly Uri? _address;

    private DateTimeOffset? _askedAt;
    private Task? _asking;
    private volatile bool _isLive;

    public StageWatch(
        IHttpClientFactory clients,
        IOptions<ExhibitionRefreshOptions> refresh,
        IOptions<ExhibitionDirectorOptions> director,
        TimeProvider time,
        ILogger<StageWatch> logger)
    {
        _clients = clients;
        _time = time;
        _logger = logger;
        _alwaysLive = refresh.Value.AlwaysLive;
        _address = TryGetStageAddress(director.Value.Url, out var address) ? address : null;
    }

    public bool IsLive
    {
        get
        {
            if (_alwaysLive)
            {
                return true;
            }

            if (_address is null)
            {
                return false;
            }

            AskWhenDue(_address);
            return _isLive;
        }
    }

    // The question in flight, for a test that waits for its answer.
    internal Task Asking
    {
        get
        {
            lock (_gate)
            {
                return _asking ?? Task.CompletedTask;
            }
        }
    }

    // The address of the Director's stage for a base address; false for anything that is not an absolute http or
    // https address without a query.
    internal static bool TryGetStageAddress(string? url, out Uri address)
    {
        address = null!;

        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            || parsed.Query.Length > 0
            || parsed.Fragment.Length > 0)
        {
            return false;
        }

        address = new Uri(parsed.AbsoluteUri.TrimEnd('/') + StagePath);
        return true;
    }

    // Only the member "live", and only a true: anything else is a stage that is not live.
    internal static bool ReadLive(ReadOnlyMemory<byte> answer)
    {
        using var document = JsonDocument.Parse(answer);

        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty(LiveMember, out var live)
            && live.ValueKind == JsonValueKind.True;
    }

    private void AskWhenDue(Uri address)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();

            if (_asking is not null || (_askedAt is { } askedAt && now - askedAt < AskInterval))
            {
                return;
            }

            _askedAt = now;

            // On the pool, so the request that got here goes on at once.
            _asking = Task.Run(() => AskAsync(address));
        }
    }

    private async Task AskAsync(Uri address)
    {
        var isLive = false;

        try
        {
            using var client = _clients.CreateClient(ClientName);
            using var response = await client.GetAsync(address).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                isLive = ReadLive(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            }
        }
        catch (Exception exception)
        {
            // The Director sleeps when nobody plays a scenario, so no answer is the usual case and no warning.
            _logger.LogDebug(exception, "The Director did not say whether the stage is live, so the stage counts as idle.");
        }

        lock (_gate)
        {
            if (_isLive != isLive)
            {
                _isLive = isLive;

                if (isLive)
                {
                    _logger.LogInformation("The stage is live: the application reads the platform at its live speed.");
                }
                else
                {
                    _logger.LogInformation("The stage is idle: the application reads the platform at its idle speed.");
                }
            }

            _asking = null;
        }
    }
}
