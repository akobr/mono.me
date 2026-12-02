using System.Globalization;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace _42.Platform.Exhibition.Shared;

// The rate limit of a service: two fixed windows of one minute per client address (RateLimitBucket). It is the global
// limiter, so it counts every request, with or without an endpoint; an endpoint opts out with DisableRateLimiting().
internal static class ExhibitionRateLimiter
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static void Configure(RateLimiterOptions options, ExhibitionRateLimitOptions limits)
    {
        // The limiter's own answer is 503, which reads as an outage.
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = RejectAsync;
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, RateLimitBucket>(context =>
            RateLimitPartition.GetFixedWindowLimiter(RateLimitBucket.Of(context), bucket => new FixedWindowRateLimiterOptions
            {
                PermitLimit = bucket.Reads ? limits.ReadsPerMinute : limits.ActionsPerMinute,
                Window = Window,

                // Nothing waits for the next window: a request over the limit is answered at once.
                QueueLimit = 0,
            }));
    }

    public static string Detail(int retryAfterSeconds)
    {
        var unit = retryAfterSeconds == 1 ? "second" : "seconds";
        return string.Create(CultureInfo.InvariantCulture, $"That is a lot of requests. Try again in {retryAfterSeconds} {unit}.");
    }

    private static ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        // The limiter names the length of its window, not what is left of it: the caller may wait longer than it
        // must, never shorter.
        var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) && wait > TimeSpan.Zero ? wait : Window;
        var detail = Detail(ExhibitionProblem.RetryAfterSeconds(retryAfter));

        return new ValueTask(ExhibitionProblem.WriteAsync(
            rejected.HttpContext,
            StatusCodes.Status429TooManyRequests,
            ExhibitionErrorCodes.RateLimited,
            detail,
            retryAfter: retryAfter));
    }
}
