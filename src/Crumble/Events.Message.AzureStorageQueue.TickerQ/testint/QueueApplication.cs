using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TickerQ.DependencyInjection;
using TickerQ.Utilities.Interfaces;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>An application on TickerQ that polls the queues of Azurite.</summary>
internal sealed class QueueApplication : IAsyncDisposable
{
    private readonly IHost _host;

    private QueueApplication(IHost host)
    {
        _host = host;
    }

    /// <summary>TickerQ itself, which its dashboard can stop and start too.</summary>
    public ITickerQHostScheduler TickerQ => _host.Services.GetRequiredService<ITickerQHostScheduler>();

    /// <param name="azurite">The storage.</param>
    /// <param name="configure">Changes the settings of the events.</param>
    /// <param name="register">Adds services, or replaces the client of the queues.</param>
    public static async Task<QueueApplication> StartAsync(
        AzuriteFixture azurite,
        Action<MessagePoolingSettings>? configure = null,
        Action<IServiceCollection>? register = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.Services.AddTickerQ();
        builder.Services
            .AddSingleton(new QueueServiceClient(azurite.ConnectionString))
            .AddCrumble()
            .AddCrumbs()
            .AddMessageEvents(AzuriteFixture.Configure + configure);
        register?.Invoke(builder.Services);

        var host = builder.Build();
        host.UseTickerQ();
        await host.StartAsync();
        return new QueueApplication(host);
    }

    public Task StopAsync() => _host.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }
}
