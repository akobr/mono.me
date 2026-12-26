using System.Collections.Concurrent;
using System.Net;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble.Volume.AzureStorageBlobs.UnitTests;

/// <summary>A storage account without a blob. It keeps the addresses that it was asked for.</summary>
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

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Enqueue(request.RequestUri!.PathAndQuery);
        var response = new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) };
        response.Headers.Add("x-ms-error-code", "BlobNotFound");
        return Task.FromResult(response);
    }

    private sealed record Folder(string? VolumeKey, string? RootPath) : IVolumeContext;
}
