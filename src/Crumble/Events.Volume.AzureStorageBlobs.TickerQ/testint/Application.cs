using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TickerQ.DependencyInjection;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>An application on TickerQ that polls the volumes every half a second, set up as an application does it.</summary>
internal sealed class Application : IAsyncDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    public static readonly TimeSpan SettlingTime = TimeSpan.FromSeconds(1);

    private readonly IHost _host;

    private Application(IHost host)
    {
        _host = host;
    }

    private ITickerQHostScheduler TickerQ => _host.Services.GetRequiredService<ITickerQHostScheduler>();

    public static async Task<Application> StartAsync(
        BlobServiceClient blobs,
        VolumeLog log,
        string name = "shop",
        TickerQStartMode startMode = TickerQStartMode.Immediate,
        TimeProvider? clock = null,
        Action<IServiceCollection>? addBefore = null,
        Action<IServiceCollection>? addAfter = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = name, EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();

        builder.Services.AddTickerQ();
        builder.Services
            .AddSingleton(log)
            .AddSingleton(blobs)
            .AddSingleton(clock ?? TimeProvider.System)
            .AddCrumble()
            .AddCrumbs()
            .AddBlobVolumes();
        addBefore?.Invoke(builder.Services);
        builder.Services.AddVolumeEvents(static settings =>
        {
            settings.PoolingInterval = Interval;
            settings.SettlingTime = SettlingTime;
            settings.PageSize = 10;
        });
        addAfter?.Invoke(builder.Services);

        var host = builder.Build();
        host.UseTickerQ(startMode);
        await host.StartAsync();
        return new Application(host);
    }

    public Task StartTickerQAsync() => TickerQ.StartAsync();

    public Task StopTickerQAsync() => TickerQ.StopAsync();

    public Task StopAsync() => _host.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }
}
