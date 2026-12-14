using System;

namespace _42.Platform.Cli.Configuration;

// The 2S Platform that 42for.net hosts: its API, admin UI, exhibition and documentation. sform names the admin UI and the
// exhibition only when it talks to this API (general.baseUrl): for a platform hosted elsewhere, or a local API, they are
// another platform, where the person's account does not exist. The documentation fits every deployment.
internal static class HostedPlatform
{
    public const string API_HOST = "api.2s.42for.net";

    public static readonly Uri AdminUi = new("https://app.2s.42for.net");

    public static readonly Uri Exhibition = new("https://exhibition.2s.42for.net");

    public static readonly Uri Documentation = new("https://42for.net/platform/documentation/");

    // An absolute https address whose host is API_HOST, in any case.
    public static bool IsHostedApi(string? baseUrl)
    {
        return Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var address)
            && address.Scheme == Uri.UriSchemeHttps
            && string.Equals(address.IdnHost, API_HOST, StringComparison.OrdinalIgnoreCase);
    }
}
