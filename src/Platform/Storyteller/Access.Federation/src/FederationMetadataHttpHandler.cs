using System.Net;
using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller;

// The primary handler of the "federation-metadata" client. Issuer URLs come from project administrators, so the
// handler never uses a proxy or follows a redirect, and connects only to public addresses (PublicAddressConnector): it
// resolves the host itself and connects to the address it checked, so DNS rebinding cannot reach an internal one.
public static class FederationMetadataHttpHandler
{
    public const string HttpClientName = "federation-metadata";

    public const int MaxResponseBytes = 512 * 1024;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static SocketsHttpHandler Create(FederationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = Timeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        // Development and tests may run their issuer on localhost.
        if (!options.AllowPrivateNetworks)
        {
            handler.ConnectCallback = PublicAddressConnector.ConnectAsync;
        }

        return handler;
    }
}
