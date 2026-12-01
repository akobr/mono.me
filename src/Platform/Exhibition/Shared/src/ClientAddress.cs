using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Shared;

// Whose request it is, for the rate limit: the address of the connection after the forwarded headers, which is the
// one the Container Apps ingress saw. A server without an address (a test server) puts every caller into one bucket.
internal static class ClientAddress
{
    public const string Unknown = "unknown";

    public static string Of(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;

        if (address is null)
        {
            return Unknown;
        }

        // The same client is 203.0.113.7 in a header and ::ffff:203.0.113.7 on a dual-stack socket.
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }
}
