using System.Diagnostics.CodeAnalysis;
using Azure.Core;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// A request of the SDK to FakeBlobService: its headers by name, case-insensitive, each with its values in order.
internal sealed class FakeRequest : Request
{
    private readonly Dictionary<string, List<string>> headers = new(StringComparer.OrdinalIgnoreCase);

    public override string ClientRequestId { get; set; } = Guid.NewGuid().ToString();

    public override void Dispose()
    {
    }

    protected override void AddHeader(string name, string value)
    {
        if (!headers.TryGetValue(name, out var values))
        {
            headers[name] = values = [];
        }

        values.Add(value);
    }

    protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value)
    {
        value = headers.TryGetValue(name, out var values) ? string.Join(",", values) : null;
        return value is not null;
    }

    protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
    {
        values = headers.TryGetValue(name, out var found) ? found : null;
        return values is not null;
    }

    protected override bool ContainsHeader(string name)
    {
        return headers.ContainsKey(name);
    }

    protected override bool RemoveHeader(string name)
    {
        return headers.Remove(name);
    }

    protected override IEnumerable<HttpHeader> EnumerateHeaders()
    {
        return headers.Select(header => new HttpHeader(header.Key, string.Join(",", header.Value)));
    }
}
