using _42.Crumble.Runtime.Orleans.IntegrationTests;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;
using Testcontainers.Azurite;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), and clusters in this process that poll its queues.</summary>
public class AzuriteFixture : IAsyncLifetime
{
    public const int MaxDequeueCount = 3;

    private const string ConnectionKey = "Queues";

    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public QueueServiceClient Queues { get; private set; } = null!;

    public virtual async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        Queues = new QueueServiceClient(_container.GetConnectionString());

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

    public async Task<TestCluster> StartClusterAsync(short silos)
    {
        var builder = new TestClusterBuilder(silos);
        builder.Properties[ConnectionKey] = _container.GetConnectionString();
        builder.AddSiloBuilderConfigurator<SiloConfigurator>();
        var cluster = builder.Build();
        await cluster.DeployAsync();
        return cluster;
    }

    private sealed class SiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            var connection = siloBuilder.Configuration[ConnectionKey]!;
            siloBuilder.ConfigureServices(services => services
                .AddSingleton(new QueueServiceClient(connection))
                .AddSingleton<IGrainStorage, StateStore>()
                .AddCrumble()
                .AddCrumbs()
                .AddMessageActions(static settings =>
                {
                    settings.PoolingMaxInterval = TimeSpan.FromMilliseconds(500);
                    settings.VisibilityTimeout = TimeSpan.FromSeconds(2);
                    settings.MaxDequeueCount = MaxDequeueCount;
                }));
        }
    }
}
