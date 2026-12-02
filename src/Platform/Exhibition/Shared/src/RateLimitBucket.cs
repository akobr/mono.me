using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Shared;

// One window of the rate limit: a client address has two, its reads (GET, HEAD) and its actions (everything else),
// so that a page that polls never uses up the visitor's actions.
internal readonly record struct RateLimitBucket(string Address, bool Reads)
{
    public static RateLimitBucket Of(HttpContext context)
    {
        var method = context.Request.Method;
        return new RateLimitBucket(ClientAddress.Of(context), HttpMethods.IsGet(method) || HttpMethods.IsHead(method));
    }
}
