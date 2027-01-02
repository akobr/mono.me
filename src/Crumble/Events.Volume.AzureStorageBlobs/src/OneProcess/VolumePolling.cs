using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Sweeps over one volume in a host of one process: at its start, and then at each interval.</summary>
/// <param name="volumeKey">The key of the volume.</param>
/// <param name="sweeper">Does the sweeps.</param>
/// <param name="store">The place for the position of <paramref name="sweeper"/>.</param>
/// <param name="start">When the application started. At its first start, what was in the volume before is not new.</param>
/// <param name="host">Says whether crumbs can start.</param>
/// <param name="settings">Are read for each sweep.</param>
/// <param name="clock">The clock of the host.</param>
/// <param name="logger">The logger of the host.</param>
internal sealed class VolumePolling(
    string volumeKey,
    VolumeSweeper sweeper,
    BlobVolumeSweepStore store,
    DateTimeOffset start,
    ICrumbHostState host,
    IOptionsMonitor<VolumePoolingSettings> settings,
    TimeProvider clock,
    ILogger logger)
{
    /// <summary>How often a polling that has to wait for the host asks it.</summary>
    private static readonly TimeSpan HostCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>A delay cannot be longer than 49 days, but the interval can.</summary>
    private static readonly TimeSpan LongestDelay = TimeSpan.FromDays(1);

    /// <summary>The last valid one. Settings that somebody changes while the application runs can be wrong.</summary>
    private TimeSpan _interval = settings.CurrentValue.PoolingInterval;

    /// <summary>Polls until <paramref name="stopping"/>. It never fails.</summary>
    public async Task RunAsync(CancellationToken stopping)
    {
        while (await WaitForHostAsync(stopping))
        {
            var begin = clock.GetTimestamp();
            await SweepAsync(stopping);

            while (!stopping.IsCancellationRequested && _interval - clock.GetElapsedTime(begin) is { Ticks: > 0 } left)
            {
                await WaitAsync(left < LongestDelay ? left : LongestDelay, stopping);
            }
        }
    }

    /// <summary>One sweep with all its pages, or what is left of one. After a failure the next one goes on from there.</summary>
    private async Task SweepAsync(CancellationToken stopping)
    {
        var goesOn = true;

        while (goesOn && await WaitForHostAsync(stopping))
        {
            var hasSettings = false;

            try
            {
                _interval = settings.CurrentValue.PoolingInterval;
                hasSettings = true;
                goesOn = store.Position is null ? await FindPositionAsync(stopping) : await sweeper.HandlePageAsync(stopping);
            }
            catch (Exception exception) when (stopping.IsCancellationRequested || !host.TakesCalls)
            {
                logger.LogInformation(exception, "No crumb can start now. A page of the volume '{VolumeKey}' is given up, and it is listed again later.", volumeKey);
            }
            catch (Exception exception) when (hasSettings && (store.Position is null || !sweeper.IsStored))
            {
                // the volume itself can be fine, so the log has to name the other container
                logger.LogWarning(exception, "Unable to read or write the position of the volume '{VolumeKey}', which is in the container '{ContainerName}' of the same account. Until this works, no more crumbs of the volume start. The application needs the right to read and write there, and to create this container when it is missing. The next interval tries again.", volumeKey, BlobVolumeSweepStore.ContainerName);
                goesOn = false;
            }
            catch (Exception exception)
            {
                sweeper.LogFailure(exception);
                goesOn = false;
            }
        }
    }

    /// <summary>Reads the position, or begins without one. A storage that does not answer is a failure, and no first start.</summary>
    /// <returns>Whether there can be something new.</returns>
    private async Task<bool> FindPositionAsync(CancellationToken stopping)
    {
        var begin = start;

        try
        {
            if (await store.ReadAsync(stopping))
            {
                return true;
            }
        }
        catch (JsonException exception)
        {
            sweeper.LogLostState(exception);
            begin = clock.GetUtcNow();
        }

        // The times of the entities are from the clock of the storage. When the one of the host is ahead, a sweep would find the
        // begin in the future, and take entities from shortly before it for new ones.
        await sweeper.BeginAsync(store.StorageTime < begin ? store.StorageTime.Value : begin);

        // Until the settling time is over, a sweep finds nothing. It would only see that the clocks of a storage differ by up to
        // a second, which has the same effect.
        return clock.GetUtcNow() - begin > settings.CurrentValue.SettlingTime;
    }

    /// <returns>Whether the host takes calls, or <see langword="false"/> when it stops.</returns>
    private async Task<bool> WaitForHostAsync(CancellationToken stopping)
    {
        while (!host.TakesCalls && !stopping.IsCancellationRequested)
        {
            await WaitAsync(HostCheckInterval, stopping);
        }

        return !stopping.IsCancellationRequested;
    }

    private async Task WaitAsync(TimeSpan time, CancellationToken stopping)
    {
        await Task.Delay(time, clock, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
