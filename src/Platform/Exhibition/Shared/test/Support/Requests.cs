using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// The requests of the tests, as a browser or the ingress sends them.
internal static class Requests
{
    public const string ForwardedFor = "X-Forwarded-For";

    public static HttpRequestMessage Get(string path, string? forwardedFor = null, string? origin = null)
    {
        return With(new HttpRequestMessage(HttpMethod.Get, path), forwardedFor, origin);
    }

    // An action with a body that the endpoint takes.
    public static HttpRequestMessage Post(string path, string? forwardedFor = null, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { employee = "Wile", days = 2 }) };
        return With(request, forwardedFor, origin);
    }

    // An action with a body as it is given, for the bodies that an endpoint must refuse.
    public static HttpRequestMessage PostBody(string path, string body, string contentType)
    {
        return new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }

    // What a browser asks before a request that is not simple: may this origin send this method with these headers?
    public static HttpRequestMessage Preflight(string path, string method, string origin = ExhibitionTestHost.Origin, string? headers = null, string? forwardedFor = null)
    {
        var request = With(new HttpRequestMessage(HttpMethod.Options, path), forwardedFor, origin);
        request.Headers.Add("Access-Control-Request-Method", method);

        if (headers is not null)
        {
            request.Headers.Add("Access-Control-Request-Headers", headers);
        }

        return request;
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    // The value of a response header, or null without it. Content headers (Allow) are looked at as well.
    public static string? Header(this HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
        {
            return string.Join(", ", values);
        }

        return null;
    }

    private static HttpRequestMessage With(HttpRequestMessage request, string? forwardedFor, string? origin)
    {
        if (forwardedFor is not null)
        {
            request.Headers.Add(ForwardedFor, forwardedFor);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }
}
