using Azure.Data.Tables;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), with the table of the journal, which the journal does not create.</summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public TableServiceClient Service { get; private set; } = null!;

    public TableClient Crumbs => Service.GetTableClient("Crumbs");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Service = new TableServiceClient(_container.GetConnectionString());
        await Crumbs.CreateAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
