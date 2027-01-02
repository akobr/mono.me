using Azure.Storage.Queues;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>Azurite in a container (needs Docker) with the queues of the tests.</summary>
public class AzuriteFixture : IAsyncLifetime
{
    public const int MaxDequeueCount = 3;

    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public QueueServiceClient Queues { get; private set; } = null!;

    /// <summary>The settings of each host that polls the queues, which make a test short.</summary>
    public static void Configure(MessagePoolingSettings settings)
    {
        settings.PoolingMaxInterval = TimeSpan.FromMilliseconds(500);
        settings.VisibilityTimeout = TimeSpan.FromSeconds(2);
        settings.MaxDequeueCount = MaxDequeueCount;
    }

    public virtual async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Queues = new QueueServiceClient(ConnectionString);

        // not "late", and no poison queue
        foreach (var queue in new[] { "messages", "texts", "shared", "failing", "slow", "stopping" })
        {
            await Queues.CreateQueueAsync(queue);
        }
    }

    public virtual async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
