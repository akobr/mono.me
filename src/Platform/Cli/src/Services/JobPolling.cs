using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace _42.Platform.Cli.Services;

/// <summary>
/// Waits for a job the server runs in the background: reads it again after each delay of its schedule (the last delay
/// repeats) until the job ends or the timeout runs out.
/// </summary>
public abstract class JobPolling
{
    private readonly IReadOnlyList<TimeSpan> _delays;

    protected JobPolling(IReadOnlyList<TimeSpan> delays)
    {
        if (delays.Count == 0)
        {
            throw new ArgumentException("A schedule needs at least one delay.", nameof(delays));
        }

        _delays = delays;
    }

    /// <summary>
    /// Reads the job until <paramref name="isDone"/> holds.
    /// </summary>
    /// <returns>The last read state, and whether the job ended before the timeout.</returns>
    public async Task<(T Job, bool IsDone)> WaitAsync<T>(Func<Task<T>> read, Func<T, bool> isDone, TimeSpan timeout, Action<T>? onRead = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var job = await read();
        var attempt = 0;

        while (!isDone(job))
        {
            if (stopwatch.Elapsed >= timeout)
            {
                return (job, false);
            }

            await DelayAsync(_delays[Math.Min(attempt++, _delays.Count - 1)]);
            job = await read();
            onRead?.Invoke(job);
        }

        return (job, true);
    }

    protected virtual Task DelayAsync(TimeSpan delay)
    {
        return Task.Delay(delay);
    }
}
