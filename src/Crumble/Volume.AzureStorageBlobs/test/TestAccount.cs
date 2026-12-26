using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble.Volume.AzureStorageBlobs.UnitTests;

/// <summary>
/// A storage account that finds no blob, and gives <see cref="Names"/> in each listing. It keeps the addresses that it was
/// asked for.
/// </summary>
internal sealed class TestAccount : HttpMessageHandler
{
    private readonly ConcurrentQueue<string> _requests = new();

    public TestAccount(string address = "https://account.blob.core.windows.net", bool trimsSlashes = true)
    {
        Blobs = new BlobServiceClient(
            new Uri(address),
            new BlobClientOptions { Transport = new HttpClientTransport(this), TrimBlobNameSlashes = trimsSlashes });
    }

    public BlobServiceClient Blobs { get; }

    /// <summary>Gets or sets the names in a listing, whatever its prefix is.</summary>
    public string[] Names { get; set; } = [];

    /// <summary>Gets the path and query of each request.</summary>
    public IEnumerable<string> Requests => _requests;

    /// <summary>The client that a crumb gets for this volume and folder.</summary>
    public IVolumeClient Open(string? volumeKey, string? rootPath = null)
    {
        using var services = new ServiceCollection()
            .AddSingleton(Blobs)
            .AddSingleton(new Folder(volumeKey, rootPath))
            .AddCrumble()
            .AddBlobVolumes()
            .BuildServiceProvider(validateScopes: true);
        using var crumb = services.CreateScope();
        return crumb.ServiceProvider.GetRequiredService<IVolumeClient<Folder>>();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Enqueue(request.RequestUri!.PathAndQuery);

        // an answer that is there at once would hide what a client does while it waits
        await Task.Delay(1, cancellationToken).ConfigureAwait(false);
        return request.RequestUri.Query.Contains("comp=list", StringComparison.Ordinal) ? CreateListing() : CreateNotFound();
    }

    private static HttpResponseMessage CreateNotFound()
    {
        var response = new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) };
        response.Headers.Add("x-ms-error-code", "BlobNotFound");
        return response;
    }

    private HttpResponseMessage CreateListing()
    {
        var blobs = Names.Select(static name => new XElement("Blob", new XElement("Name", name), new XElement("Properties")));
        var listing = new XElement("EnumerationResults", new XElement("Blobs", blobs), new XElement("NextMarker"));
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(listing.ToString(), Encoding.UTF8, "application/xml") };
    }

    private sealed record Folder(string? VolumeKey, string? RootPath) : IVolumeContext;
}
