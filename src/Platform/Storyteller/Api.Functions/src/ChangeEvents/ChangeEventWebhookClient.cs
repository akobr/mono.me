using System.Diagnostics;
using System.Net;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The HTTP client of the webhooks (spec 424-49, section 8.5). Their URLs come from project administrators, so the handler
// never uses a proxy, follows a redirect, keeps a cookie or decompresses, connects only to public addresses
// (PublicAddressConnector, unless ChangeEvents:Webhooks:AllowPrivateNetworks for local work) and reads at most 16 KB of
// answer headers; requests are HTTP/1.1, which the connect callback covers (HTTP/3 would bypass it). It sends no trace
// context (traceparent, tracestate, baggage): a receiver learns nothing of the platform's own telemetry. The connection
// gets a shorter time than the answer, so a host that drops the connection attempt holds a worker of the shared delivery
// queue for less.
public static class ChangeEventWebhookClient
{
    public const string HttpClientName = "change-event-webhooks";

    public const string UserAgent = "2S-Platform-Webhooks/1";

    public const string ContentType = ChangeCloudEvent.BatchContentType + "; charset=utf-8";

    // In KB, as SocketsHttpHandler counts it.
    public const int MaxResponseHeadersKilobytes = 16;

    // What an answer's body may hold that is drained to reuse the connection; the delivery never reads it.
    public const int MaxResponseDrainBytes = 16 * 1024;

    // The most a connection (TCP and TLS) may take, within ChangeEvents:Webhooks:TimeoutSeconds.
    public const int MaxConnectSeconds = 5;

    // Marks the requests of this client, so the telemetry initializer finds them and keeps only their host.
    public static readonly HttpRequestOptionsKey<bool> RequestMark = new("42.Platform.Storyteller.ChangeEventWebhook");

    public static SocketsHttpHandler CreateHandler(ChangeEventWebhookOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            MaxResponseHeadersLength = MaxResponseHeadersKilobytes,
            MaxResponseDrainSize = MaxResponseDrainBytes,
            ConnectTimeout = TimeSpan.FromSeconds(Math.Min(options.TimeoutSeconds, MaxConnectSeconds)),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),

            // the request is still traced (its dependency telemetry keeps only the host), but injects no trace headers
            ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        };

        if (!options.AllowPrivateNetworks)
        {
            handler.ConnectCallback = PublicAddressConnector.ConnectAsync;
        }

        return handler;
    }
}
