using Azure.Storage.Blobs;
using Testcontainers.Azurite;

namespace _42.Platform.Storyteller.Backend.AzureStorage.IntegrationTests;

// Azurite in Docker, the storage account of the archives, or a running instance whose connection string
// AZURITE_CONNECTION_STRING names. Each test works in a blob container of its own, so the tests share one Azurite.
public sealed class AzuriteFixture : IAsyncLifetime
{
    // Pinned by digest: a tag of MCR can move (see CosmosTestEmulator).
    public const string Image = "mcr.microsoft.com/azure-storage/azurite:3.35.0@sha256:647c63a91102a9d8e8000aab803436e1fc85fbb285e7ce830a82ee5d6661cf37";

    private AzuriteContainer? _container;

    public string ConnectionString { get; private set; } = string.Empty;

    // A new, empty container of the account, named as the production one with a suffix.
    public BlobContainerClient CreateContainer()
    {
        return new BlobServiceClient(ConnectionString).GetBlobContainerClient($"configuration-transfers-{Guid.NewGuid():N}");
    }

    public async ValueTask InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable("AZURITE_CONNECTION_STRING");

        if (!string.IsNullOrWhiteSpace(configured))
        {
            ConnectionString = configured;
            return;
        }

        // the SDK may speak a newer storage API version than the pinned Azurite knows; the tests check the platform's
        // code, not the emulator's version handling
        _container = new AzuriteBuilder(Image)
            .WithInMemoryPersistence()
            .WithCommand("--skipApiVersionCheck")
            .Build();

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await _container.StartAsync(cancellation.Token);
        ConnectionString = _container.GetConnectionString();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
