using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Orleans;
using Orleans.Hosting;
using Orleans.Reminders;
using Orleans.Reminders.Diagnostics;
using Orleans.Storage;
using Orleans.TestingHost;
using Orleans.Timers;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A cluster of two silos that runs the time triggers of this project, set up as an application does it. The test moves
/// the clock of its reminders. The reminders and the state of the scheduler stay when the cluster is started again.
/// </summary>
internal sealed class SchedulerCluster : IObserver<ReminderEvents.ReminderEvent>, IAsyncDisposable
{
    private readonly FakeTimeProvider _clock;
    private readonly KeptReminders _reminders = new();
    private readonly KeptStates _states = new();
    private readonly ConcurrentDictionary<object, bool> _armed = new();
    private readonly IDisposable _subscription;
    private InProcessTestCluster? _cluster;
    private int _ticks;

    /// <summary>Creates the cluster without starting it.</summary>
    /// <param name="now">The time on the clock of the reminders, in UTC.</param>
    public SchedulerCluster(string now)
    {
        _clock = new FakeTimeProvider(Utc(now));
        _subscription = ReminderEvents.AllEvents.Subscribe(this);
    }

    public ScheduleLog Log { get; } = new();

    /// <summary>Gets what the silos have in addition to the setup of an application.</summary>
    public Action<IServiceCollection> Configure { get; init; } = static _ => { };

    public IEnumerable<ReminderEntry> Reminders => _reminders.Rows;

    public static DateTime Utc(string time)
    {
        return DateTime.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    public async Task StartAsync()
    {
        var builder = new InProcessTestClusterBuilder(2);
        builder.Options.ConfigureFileLogging = false;
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddReminders();
            silo.Services
                .AddSingleton<IReminderTable>(_reminders)
                .AddSingleton<IGrainStorage>(_states)
                .AddKeyedSingleton<TimeProvider>(ReminderTimeProviderNames.Reminders, _clock)
                .AddSingleton(Log)
                .AddCrumble()
                .AddCrumbs()
                .AddTimeActions();
            Configure(silo.Services);
        });

        _cluster = builder.Build();
        await _cluster.DeployAsync();
        await WaitForOwnerAsync();
    }

    /// <summary>Starts one more silo in the running cluster.</summary>
    /// <returns>A task that completes when the silo is active, and fails when it does not start.</returns>
    public Task AddSiloAsync() => _cluster!.StartAdditionalSiloAsync();

    public async Task StopAsync()
    {
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync();
            await _cluster.DisposeAsync();
            _cluster = null;
        }

        _armed.Clear();
    }

    public void MoveClockTo(string now) => _clock.SetUtcNow(Utc(now));

    /// <summary>Moves the clock to a time when a tick is due, and waits until the scheduler has handled it.</summary>
    /// <param name="now">The new time, in UTC.</param>
    /// <returns>A task that completes when the reminder waits for its next tick. A clock that moves earlier jumps over it.</returns>
    public async Task TickAsync(string now)
    {
        var ticks = Volatile.Read(ref _ticks);
        MoveClockTo(now);
        await WaitAsync(() => Volatile.Read(ref _ticks) > ticks && _armed.Count == 1, "The scheduler did not tick.");
    }

    public async ValueTask DisposeAsync()
    {
        // a silo waits for its running crumbs, so a test that fails before it releases this one would never end
        Log.ReleaseSlow();
        await StopAsync();
        _subscription.Dispose();
    }

    void IObserver<ReminderEvents.ReminderEvent>.OnNext(ReminderEvents.ReminderEvent value)
    {
        // the events are of all clusters in this process
        if (value.SiloAddress is null || _cluster?.ContainsSilo(value.SiloAddress) != true)
        {
            return;
        }

        switch (value)
        {
            case ReminderEvents.LocalReminderTickWaitArmed armed:
                _armed[armed.Identity] = true;
                break;

            case ReminderEvents.LocalReminderStopped stopped:
                _armed.TryRemove(stopped.Identity, out _);
                break;

            case ReminderEvents.TickFiring:
                _armed.Clear();
                break;

            case ReminderEvents.TickCompleted:
                Interlocked.Increment(ref _ticks);
                break;
        }
    }

    void IObserver<ReminderEvents.ReminderEvent>.OnCompleted()
    {
        // no operation
    }

    void IObserver<ReminderEvents.ReminderEvent>.OnError(Exception error)
    {
        // no operation
    }

    private static async Task WaitAsync(Func<bool> condition, string problem)
    {
        var waiting = Stopwatch.StartNew();

        while (!condition())
        {
            if (waiting.Elapsed > Rendezvous.Timeout)
            {
                throw new TimeoutException(problem);
            }

            await Task.Delay(10);
        }
    }

    /// <summary>The reminder can move from the silo that started first to the other one, and it must not tick on the way.</summary>
    private async Task WaitForOwnerAsync()
    {
        var steady = Stopwatch.StartNew();
        object? owner = null;

        await WaitAsync(
            () =>
            {
                var armed = _armed.Keys.ToArray();
                var current = armed.Length == 1 ? armed[0] : null;

                if (current is null || current != owner)
                {
                    owner = current;
                    steady.Restart();
                }

                return steady.ElapsedMilliseconds > 300;
            },
            "No silo has the reminder of the scheduler.");
    }
}
