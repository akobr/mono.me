using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// The server of the HTTP tests: it records each request as it arrived (its body read here as UTF-8, whatever its
// charset, so a request the observer read is still whole) and answers by Answer, 200 with no content by default. It
// records its disposal.
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly List<ReceivedRequest> requests = [];

    public Func<ReceivedRequest, CancellationToken, Task<HttpResponseMessage>> Answer { get; set; } = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    public bool Disposed { get; private set; }

    public IReadOnlyList<ReceivedRequest> Requests
    {
        get
        {
            lock (requests)
            {
                return [.. requests];
            }
        }
    }

    // An answer with the bytes of text in a content that can seek, with contentType as its Content-Type header.
    public static HttpResponseMessage Text(HttpStatusCode status, string text, string? contentType)
    {
        return With(status, new ByteArrayContent(Encoding.UTF8.GetBytes(text)), contentType);
    }

    // An answer whose content is read from a stream that cannot seek.
    public static HttpResponseMessage Stream(HttpStatusCode status, Stream stream, string? contentType)
    {
        return With(status, new StreamContent(stream), contentType);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var received = new ReceivedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Select(header => (header.Key, string.Join(", ", header.Value))).ToList(),
            request.Content is null ? null : Encoding.UTF8.GetString(await request.Content.ReadAsByteArrayAsync(cancellationToken)));
        lock (requests)
        {
            requests.Add(received);
        }

        return await Answer(received, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }

    private static HttpResponseMessage With(HttpStatusCode status, HttpContent content, string? contentType)
    {
        if (contentType is not null)
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        return new HttpResponseMessage(status) { Content = content };
    }

    public sealed record ReceivedRequest(HttpMethod Method, Uri Uri, IReadOnlyList<(string Name, string Value)> Headers, string? Body)
    {
        public string Path => Uri.AbsolutePath;
    }
}
