using _42.Crumble.InProcess;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TickerQ.DependencyInjection;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Enums;

// the name that the linked tests use
namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>An application on TickerQ with the crumbs of this project, started.</summary>
internal sealed class Application : IAsyncDisposable
{
    private readonly IHost _host;

    public Application()
        : this(static _ => { })
    {
    }

    /// <param name="configure">Adds the services of the test.</param>
    /// <param name="configureJobs">Sets TickerQ up, which keeps its jobs in memory without it.</param>
    /// <param name="startMode">When TickerQ starts.</param>
    public Application(
        Action<IServiceCollection> configure,
        Action<TickerOptionsBuilder<TimeTickerEntity, CronTickerEntity>>? configureJobs = null,
        TickerQStartMode startMode = TickerQStartMode.Immediate)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();

        builder.Services.AddTickerQ(configureJobs);
        builder.Services
            .AddSingleton<Checkpoint>()
            .AddSingleton<OrderLog>()
            .AddSingleton<InProcessEvents>()
            .AddCrumble()
            .AddCrumbs();
        configure(builder.Services);

        _host = builder.Build();
        _host.UseTickerQ(startMode);
        _host.Start();
    }

    public IFlowClient Flow => Get<IFlowClient>();

    public InProcessEvents Events => Get<InProcessEvents>();

    public Checkpoint Checkpoint => Get<Checkpoint>();

    public T Get<T>()
        where T : notnull
    {
        return _host.Services.GetRequiredService<T>();
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => _host.StopAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }
}
