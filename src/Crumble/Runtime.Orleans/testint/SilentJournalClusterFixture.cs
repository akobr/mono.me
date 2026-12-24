using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A cluster whose journal never answers. A crumb waits for one record as long as <see cref="JournalTimeout"/>.</summary>
public sealed class SilentJournalClusterFixture : CrumbClusterFixture
{
    public static readonly TimeSpan JournalTimeout = TimeSpan.FromSeconds(1);

    protected override void Configure(TestClusterBuilder builder)
    {
        base.Configure(builder);
        builder.AddSiloBuilderConfigurator<SilentJournalConfigurator>();
    }

    private sealed class SilentJournalConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.ConfigureServices(static services => services
                .AddSingleton<IJournalClient, SilentJournal>()
                .AddSingleton(new JournalGuard { Timeout = JournalTimeout, Pause = TimeSpan.FromMinutes(5) }));
        }
    }

    private sealed class SilentJournal : IJournalClient
    {
        public Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context) => new TaskCompletionSource().Task;

        public Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context) => new TaskCompletionSource().Task;
    }
}
