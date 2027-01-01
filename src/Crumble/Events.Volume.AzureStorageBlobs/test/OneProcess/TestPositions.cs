using System.Collections.Concurrent;
using _42.Crumble.Testing;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Moq;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>The container with the positions, in memory. It is missing until somebody creates it.</summary>
internal sealed class TestPositions
{
    private readonly TestVolume _volume;
    private volatile bool _isCreated;

    /// <param name="volume">A volume of the account that gets the container. Its clock is the one of the storage.</param>
    public TestPositions(TestVolume volume)
    {
        _volume = volume;
        var container = new Mock<BlobContainerClient>();
        container.Setup(static it => it.GetBlobClient(It.IsAny<string>())).Returns((string name) => CreateBlob(name));
        container
            .Setup(static it => it.CreateIfNotExistsAsync(It.IsAny<PublicAccessType>(), It.IsAny<IDictionary<string, string>>(), It.IsAny<BlobContainerEncryptionScopeOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                _isCreated = true;
                return null!;
            });
        Mock.Get(volume.Client).Setup(static it => it.GetBlobContainerClient("crumble-volume-events")).Returns(container.Object);
    }

    /// <summary>Gets the content of each blob by its name.</summary>
    public ConcurrentDictionary<string, string> Blobs { get; } = [];

    /// <summary>Gets the names of the blobs that were asked for.</summary>
    public ConcurrentQueue<string> Reads { get; } = [];

    /// <summary>Gets or sets what happens before a blob is read.</summary>
    public Func<CancellationToken, Task> OnRead { get; set; } = static _ => Task.CompletedTask;

    /// <summary>Gets or sets what happens before a blob is written.</summary>
    public Func<CancellationToken, Task> OnWrite { get; set; } = static _ => Task.CompletedTask;

    private BlobClient CreateBlob(string name)
    {
        var blob = new Mock<BlobClient>();
        blob.Setup(static it => it.DownloadContentAsync(It.IsAny<CancellationToken>())).Returns(async (CancellationToken cancellation) =>
        {
            Reads.Enqueue(name);
            await OnRead(cancellation);
            ThrowIfNotCreated();

            return Blobs.TryGetValue(name, out var content)
                ? Response.FromValue(BlobsModelFactory.BlobDownloadResult(BinaryData.FromString(content)), _volume.CreateResponse())
                : throw new RequestFailedException(_volume.CreateResponse("BlobNotFound"));
        });
        blob
            .Setup(static it => it.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Returns(async (BinaryData content, BlobUploadOptions _, CancellationToken cancellation) =>
            {
                await OnWrite(cancellation);
                ThrowIfNotCreated();
                Blobs[name] = content.ToString();
                return null!;
            });
        return blob.Object;
    }

    private void ThrowIfNotCreated()
    {
        if (!_isCreated)
        {
            throw new RequestFailedException(_volume.CreateResponse("ContainerNotFound"));
        }
    }
}
