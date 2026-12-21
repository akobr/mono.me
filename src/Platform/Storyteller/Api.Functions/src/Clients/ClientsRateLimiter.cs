using System.Net;
using System.Threading.RateLimiting;

using Microsoft.Azure.Functions.Worker.Http;

namespace _42.Platform.Storyteller.Api.Clients;

// The rate limit of the internal endpoint of the clients: a fixed window per client address, of this instance. A client
// asks once an hour (sform) or once in five minutes per tab (the admin UI), so an office behind one address stays far below.
public sealed class ClientsRateLimiter : IDisposable
{
    public const int PermitsPerWindow = 60;

    private const string ForwardedForHeader = "X-Forwarded-For";
    private const string UnknownAddress = "unknown";

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PermitsPerWindow,
            Window = Window,

            // Nothing waits for the next window: a request over the limit is answered at once.
            QueueLimit = 0,
        }));

    public static TimeSpan Window { get; } = TimeSpan.FromMinutes(1);

    public bool TryAcquire(HttpRequestData request, out TimeSpan retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(AddressOf(request));
        retryAfter = !lease.IsAcquired && lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) && wait > TimeSpan.Zero ? wait : Window;
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        _limiter.Dispose();
    }

    // The last address of X-Forwarded-For, which the front end of Azure appends (with its port): the ones before it come
    // from the caller, who could write a new one for each request. Without the header (the local host) every caller shares
    // one window.
    internal static string AddressOf(HttpRequestData request)
    {
        if (!request.Headers.TryGetValues(ForwardedForHeader, out var values))
        {
            return UnknownAddress;
        }

        var last = string.Join(',', values).Split(',')[^1].Trim();

        if (!IPEndPoint.TryParse(last, out var endpoint))
        {
            return UnknownAddress;
        }

        // The same client is 203.0.113.7 or ::ffff:203.0.113.7.
        var address = endpoint.Address;
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }
}
