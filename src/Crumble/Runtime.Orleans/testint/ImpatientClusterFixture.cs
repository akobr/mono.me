using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.TestingHost;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A cluster where an ordinary call that gets no answer within <see cref="ResponseTimeout"/> fails.</summary>
public sealed class ImpatientClusterFixture : CrumbClusterFixture
{
    public static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(1.5);

    protected override void Configure(TestClusterBuilder builder)
    {
        base.Configure(builder);
        builder.AddSiloBuilderConfigurator<TimeoutConfigurator>();
        builder.AddClientBuilderConfigurator<TimeoutConfigurator>();
    }

    private sealed class TimeoutConfigurator : ISiloConfigurator, IClientBuilderConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.ConfigureServices(static services => services
                .Configure<SiloMessagingOptions>(static options => options.ResponseTimeout = ResponseTimeout));
        }

        public void Configure(IConfiguration configuration, IClientBuilder clientBuilder)
        {
            clientBuilder.ConfigureServices(static services => services
                .Configure<ClientMessagingOptions>(static options => options.ResponseTimeout = ResponseTimeout));
        }
    }
}
