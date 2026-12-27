using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), and hosts with the journal that use it.</summary>
public class AzuriteFixture : IAsyncLifetime
{
    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public TableServiceClient Tables { get; private set; } = null!;

    public BlobServiceClient Blobs { get; private set; } = null!;

    public QueueServiceClient Queues { get; private set; } = null!;

    public virtual async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        var connection = _container.GetConnectionString();
        Tables = new TableServiceClient(connection);
        Blobs = new BlobServiceClient(connection);
        Queues = new QueueServiceClient(connection);
    }

    public virtual async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Starts a host with the journal, which creates its table and container.</summary>
    /// <param name="configure">The settings of the journal.</param>
    /// <param name="hasBlobs">Whether the application has a client for blobs.</param>
    public async Task<IHost> StartHostAsync(Action<TableJournalSettings>? configure = null, bool hasBlobs = true)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services
            .AddSingleton(Tables)
            .AddTableJournal(configure);

        if (hasBlobs)
        {
            builder.Services.AddSingleton(Blobs);
        }

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }
}
