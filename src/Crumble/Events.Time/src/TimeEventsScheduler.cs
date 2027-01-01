using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>
/// Starts the crumbs of the time events on a host of one process, each one when it is due. What was due while the application
/// did not run is skipped. At the signal of the stop it starts nothing more, also while another service still waits for its work.
/// </summary>
internal sealed class TimeEventsScheduler(
    IEventRegistry registry,
    ICrumbHostState host,
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    TimeProvider clock,
    ILogger<TimeEventsScheduler> logger) : IHostedLifecycleService, IDisposable
{
    /// <summary>
    /// The longest time between two looks at the clock. A timer does not see that somebody sets the clock, or that the computer
    /// was suspended, and the host does not say when it takes calls again.
    /// </summary>
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How late a crumb may start after the process or its host stood still. It is as much as Orleans makes up for after its
    /// cluster was down, with the default interval.
    /// </summary>
    private static readonly TimeSpan CatchUpTime = TimeSpan.FromMinutes(10);

    private readonly TimeEventStarter _starter = new(
        async (model, occurrence) =>
        {
            await using var scope = services.CreateAsyncScope();
            await model.Executor(scope.ServiceProvider, occurrence);
        },
        logger);

    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    private TimeEventSchedule[] _schedules = [];
    private DateTime _lastLook;
    private Task _scheduling = Task.CompletedTask;
    private volatile bool _isStartingCrumbs;

    /// <summary>Reads the events once, so that one with a problem is in the log once.</summary>
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        _schedules = [.. TimeEventSchedule.ReadAll(registry, logger)];
        _lastLook = GetNow();
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (_schedules.Length > 0)
        {
            // an activity of the start would be the parent of all events, as long as the application runs
            using (ExecutionContext.SuppressFlow())
            {
                _scheduling = Task.Run(RunAsync, CancellationToken.None);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Waits until the crumbs that are due have started, as long as the shutdown of the application allows.</summary>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        await _scheduling.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // a stop that may not wait comes back before the schedule has ended, also when no crumb is left
        if (_isStartingCrumbs)
        {
            logger.LogWarning("The application stops before all crumbs that are due have started. Those that are left are lost.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Ends the schedule also when the host is disposed without a stop, as after a start that failed.</summary>
    public void Dispose() => _stop.Cancel();

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var pause = await LookAsync();
            await Task.Delay(pause, clock, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>One look at the clock. It never fails, and gives back the pause before the next one.</summary>
    private async Task<TimeSpan> LookAsync()
    {
        try
        {
            var now = GetNow();

            // without a host for its crumb an event would be lost, so it waits for a later look
            if (host.TakesCalls)
            {
                await StartCrumbsAsync(now);
            }

            return GetPause(now);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The schedule of the time events failed. It goes on in {Pause}.", LongestPause);
            return LongestPause;
        }
    }

    /// <summary>Starts what was due since the last look, and waits until all of it has started.</summary>
    private async Task StartCrumbsAsync(DateTime now)
    {
        var start = _lastLook;

        if (start > now + CatchUpTime)
        {
            logger.LogWarning("The last look at the time events was at {LastLook:u}, which is after {Now:u}. A clock was wrong, and the schedule goes on from now.", start, now);
            start = now;
        }
        else if (start >= now)
        {
            // the clock went back a little, and what is due until the last look has started already
            return;
        }
        else if (start < now - CatchUpTime)
        {
            start = now - CatchUpTime;
            logger.LogWarning("Time events that were due after {LastLook:u} and not after {Start:u} are skipped, because the process was paused or its host took no calls.", _lastLook, start);
        }

        _lastLook = now;
        _isStartingCrumbs = true;

        try
        {
            await _starter.StartCrumbsAsync(_schedules, start, now);
        }
        finally
        {
            _isStartingCrumbs = false;
        }
    }

    /// <summary>
    /// The time until the next event is due after <paramref name="lookedAt"/>. A timer can fire a little early. Then nothing is
    /// due yet, and the next pause is the rest.
    /// </summary>
    private TimeSpan GetPause(DateTime lookedAt)
    {
        var next = _schedules.Min(schedule => schedule.GetNextOccurrence(lookedAt)) ?? DateTime.MaxValue;
        return TimeSpan.FromTicks(Math.Clamp((next - GetNow()).Ticks, 0, LongestPause.Ticks));
    }

    private DateTime GetNow() => clock.GetUtcNow().UtcDateTime;
}
