using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A cluster of two silos in this process, with the crumbs of this project registered on the silos and on the client,
/// and on the silos a volume client that keeps its context, a middleware that records the context it gets,
/// a tracer and a journal that a flag breaks, and a log.
/// </summary>
public class CrumbClusterFixture : IAsyncLifetime
{
    public TestCluster Cluster { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = new TestClusterBuilder(2);
        Configure(builder);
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

        GC.SuppressFinalize(this);
    }

    protected virtual void Configure(TestClusterBuilder builder)
    {
        builder.AddSiloBuilderConfigurator<SiloConfigurator>();
        builder.AddClientBuilderConfigurator<ClientConfigurator>();
    }

    private sealed class SiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.AddActivityPropagation();

            // before AddCrumble(), which adds its defaults only for what is not registered yet
            siloBuilder.ConfigureLogging(static logging => logging.AddProvider(new SiloLog()));
            siloBuilder.ConfigureServices(static services => services
                .AddSingleton<IVolumeClientFactory, ContextVolumeClientFactory>()
                .AddSingleton<IMiddlewaresProvider, RecordingMiddlewaresProvider>()
                .AddSingleton<ICrumbTracerFactory, BreakableTracerFactory>()
                .AddSingleton<IJournalClient, BreakableJournal>()
                .AddScoped<UndisposableCrumbs.Service>()
                .AddSingleton<ScheduleLog>()
                .AddCrumble()
                .AddCrumbs());
        }
    }

    private sealed class ClientConfigurator : IClientBuilderConfigurator
    {
        public void Configure(IConfiguration configuration, IClientBuilder clientBuilder)
        {
            clientBuilder.AddActivityPropagation();
            clientBuilder.ConfigureServices(static services => services.AddCrumble().AddCrumbs());
        }
    }
}
