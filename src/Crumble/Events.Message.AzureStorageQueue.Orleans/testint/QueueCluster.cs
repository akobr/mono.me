using _42.Crumble.Runtime.Orleans.IntegrationTests;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>Clusters in this process that poll the queues of Azurite.</summary>
internal static class QueueCluster
{
    private const string ConnectionKey = "Queues";

    public static async Task<TestCluster> StartAsync(AzuriteFixture azurite, short silos)
    {
        var builder = new TestClusterBuilder(silos);
        builder.Properties[ConnectionKey] = azurite.ConnectionString;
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
                .AddMessageEvents(AzuriteFixture.Configure));
        }
    }
}
