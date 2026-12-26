using Azure.Storage.Blobs;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), with the volumes of <see cref="VolumeCrumbs"/>.</summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public BlobServiceClient Blobs { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Blobs = CreateClient(new BlobClientOptions());

        // not "late"
        foreach (var volume in new[] { "files", "pages", "changes", "stopping" })
        {
            await Blobs.CreateBlobContainerAsync(volume);
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public BlobServiceClient CreateClient(BlobClientOptions options) => new(_container.GetConnectionString(), options);
}
