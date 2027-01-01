using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), with the volumes and the queue of the crumbs.</summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public BlobServiceClient Blobs { get; private set; } = null!;

    public QueueServiceClient Queues { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Blobs = new BlobServiceClient(_container.GetConnectionString());

        foreach (var volume in new[] { "files", "scans" })
        {
            await Blobs.CreateBlobContainerAsync(volume);
        }

        Queues = new QueueServiceClient(_container.GetConnectionString());
        await Queues.CreateQueueAsync("held");
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
