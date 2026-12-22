using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A request body whose first read fails, as one the observer cannot read; each later read, the send's, gives its text.
internal sealed class FailingOnceContent : HttpContent
{
    public const string Failure = "The body cannot be read now.";

    private readonly byte[] bytes;
    private int reads;

    public FailingOnceContent(string text, string contentType)
    {
        bytes = Encoding.UTF8.GetBytes(text);
        Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        return Interlocked.Increment(ref reads) == 1
            ? Task.FromException(new InvalidOperationException(Failure))
            : stream.WriteAsync(bytes).AsTask();
    }

    protected override bool TryComputeLength(out long length)
    {
        length = bytes.Length;
        return true;
    }
}
