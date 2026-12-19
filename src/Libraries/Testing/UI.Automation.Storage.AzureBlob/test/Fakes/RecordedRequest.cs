namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// A request FakeBlobService answered: its method, URL, headers (each one's values joined by ',') and body.
internal sealed record RecordedRequest(string Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    // The blob's path in its container, unescaped; empty for a request of the container.
    public string BlobName => Uri.UnescapeDataString(Uri.AbsolutePath.TrimStart('/').Split('/', 2) is [_, var name] ? name : string.Empty);

    public string? Header(string name)
    {
        return Headers.TryGetValue(name, out var value) ? value : null;
    }

    // A parameter of the query, unescaped; null when the query has none.
    public string? Query(string name)
    {
        return FakeBlobService.ParseQuery(Uri).TryGetValue(name, out var value) ? value : null;
    }
}
