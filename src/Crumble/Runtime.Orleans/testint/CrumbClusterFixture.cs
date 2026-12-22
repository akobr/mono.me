using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A cluster of two silos in this process, with the crumbs of this project registered on the silos and on the client,
/// and on the silos a volume client that keeps its context and a middleware that records the context it gets.
/// </summary>
public sealed class CrumbClusterFixture : IAsyncLifetime
{
    public TestCluster Cluster { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = new TestClusterBuilder(2);
        builder.AddSiloBuilderConfigurator<SiloConfigurator>();
        builder.AddClientBuilderConfigurator<ClientConfigurator>();
        Cluster = builder.Build();
        await Cluster.DeployAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Cluster.StopAllSilosAsync();
        }
        finally
        {
            await Cluster.DisposeAsync();
        }
    }

    private sealed class SiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            // before AddCrumble(), which adds its defaults only for what is not registered yet
            siloBuilder.ConfigureServices(static services => services
                .AddSingleton<IVolumeClientFactory, ContextVolumeClientFactory>()
                .AddSingleton<IMiddlewaresProvider, RecordingMiddlewaresProvider>()
                .AddCrumble()
                .AddCrumbs());
        }
    }

    private sealed class ClientConfigurator : IClientBuilderConfigurator
    {
        public void Configure(IConfiguration configuration, IClientBuilder clientBuilder)
        {
            clientBuilder.ConfigureServices(static services => services.AddCrumble().AddCrumbs());
        }
    }
}
