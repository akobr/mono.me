using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Polls the volumes of the crumbs while a host of one process runs. Each volume has a loop of its own, so that one that fails
/// or is slow does not hold up the others. At the signal of the stop they end, also while another service still waits for its
/// work: a crumb that starts then can be lost, and its blob would not be new any more at the next start.
/// </summary>
internal sealed class VolumeEventsService(
    IEventRegistry registry,
    ICrumbHostState host,
    IServiceProvider services,
    IHostEnvironment environment,
    IHostApplicationLifetime lifetime,
    IOptionsMonitor<VolumePoolingSettings> settings,
    TimeProvider clock,
    ILogger<VolumeEventsService> logger) : IHostedLifecycleService, IDisposable
{
    private readonly CancellationTokenSource _stopping = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    private VolumePolling[] _pollings = [];
    private Task[] _loops = [];

    /// <summary>Fails, and so stops the start of the host, only for what is wrong in the application.</summary>
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        var volumes = registry.GetCheckedVolumes();

        if (volumes.Count > 0)
        {
            var account = services.GetRequiredService<BlobServiceClient>();
            var start = clock.GetUtcNow();
            _pollings = [.. volumes.Select(volume => CreatePolling(volume.Key, volume, account, start))];
        }

        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        // an activity of the start would be the parent of all events, as long as the application runs
        using (ExecutionContext.SuppressFlow())
        {
            _loops = [.. _pollings.Select(polling => Task.Run(() => polling.RunAsync(_stopping.Token), CancellationToken.None))];
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Gives up the pages that are not finished, and waits only for what cannot be given up: a crumb that is about to start, and
    /// the position of a page whose crumbs have started.
    /// </summary>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        await Task.WhenAll(_loops).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (_loops.Count(static loop => !loop.IsCompleted) is > 0 and var left)
        {
            logger.LogWarning("The application stops although {Count} volumes still have a page that has not ended. The crumbs of these pages can start again at the next start. HostOptions.ShutdownTimeout gives them more time.", left);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Ends the polling also when the host is disposed without a stop, as after a start that failed.</summary>
    public void Dispose() => _stopping.Cancel();

    private VolumePolling CreatePolling(string volumeKey, IEnumerable<VolumeCrumb> crumbs, BlobServiceClient account, DateTimeOffset start)
    {
        var store = new BlobVolumeSweepStore(account, environment.ApplicationName, volumeKey, clock);
        var sweeper = new VolumeSweeper(volumeKey, crumbs, store, account, settings, StartCrumbAsync, clock, logger, host);
        return new VolumePolling(volumeKey, sweeper, store, start, host, settings, clock, logger);
    }

    private async Task StartCrumbAsync(EventModel<VolumeEventAttribute, string> model, string blobPath)
    {
        await using var scope = services.CreateAsyncScope();
        await model.Executor(scope.ServiceProvider, blobPath);
    }
}
