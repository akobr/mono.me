using System.Diagnostics.CodeAnalysis;
using Azure;
using Azure.Core;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// An answer of FakeBlobService: a status, headers and a body in memory.
internal sealed class FakeResponse(int status, string reasonPhrase) : Response
{
    private readonly Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

    public override int Status => status;

    public override string ReasonPhrase => reasonPhrase;

    public override Stream? ContentStream { get; set; }

    public override string ClientRequestId { get; set; } = string.Empty;

    public FakeResponse WithHeader(string name, string value)
    {
        headers[name] = value;
        return this;
    }

    public override void Dispose()
    {
        // The body is in memory: a streamed download still reads it after the SDK let the answer go.
    }

    protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value)
    {
        return headers.TryGetValue(name, out value);
    }

    protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
    {
        values = headers.TryGetValue(name, out var value) ? [value] : null;
        return values is not null;
    }

    protected override bool ContainsHeader(string name)
    {
        return headers.ContainsKey(name);
    }

    protected override IEnumerable<HttpHeader> EnumerateHeaders()
    {
        return headers.Select(header => new HttpHeader(header.Key, header.Value));
    }
}
