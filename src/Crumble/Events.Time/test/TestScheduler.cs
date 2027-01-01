using System.Collections.Concurrent;
using System.Globalization;
using _42.Crumble.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Events.Time.UnitTests;

/// <summary>
/// The scheduler for one process, registered as a host does it. It keeps what the events start, and the test moves its clock.
/// All times are UTC.
/// </summary>
internal sealed class TestScheduler : ICrumbHostState, IHostApplicationLifetime, IAsyncDisposable
{
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentQueue<(string Crumb, DateTime Occurrence, DateTime Time)> _starts = new();
    private readonly ServiceProvider _services;
    private readonly IHostedLifecycleService _scheduler;

    /// <summary>Creates a scheduler with an event for each of <paramref name="crons"/>, whose crumb has the CRON as its key.</summary>
    /// <param name="now">The time on the clock.</param>
    /// <param name="crons">The CRON expressions of the events.</param>
    public TestScheduler(string now, params string[] crons)
        : this(now, [.. crons.Select(static cron => new TimeEventAttribute(cron))])
    {
        // no operation
    }

    public TestScheduler(string now, params TimeEventAttribute[] events)
    {
        Clock = new TestClock(now);

        _services = new ServiceCollection()
            .Configure<EventRegistryOptions>(registry => Array.ForEach(events, timeEvent => registry.RegisterEvent(CreateModel(timeEvent))))
            .AddSingleton<ICrumbHostState>(this)
            .AddSingleton<IHostApplicationLifetime>(this)
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton<ILogger<TimeEventsScheduler>>(Log)
            .AddScoped<ScopedService>()
            .AddCrumbleCore()
            .AddTimeEventsScheduler()
            .BuildServiceProvider(validateScopes: true);

        _scheduler = (IHostedLifecycleService)_services.GetRequiredService<IHostedService>();
    }

    public TestClock Clock { get; }

    public LogRecorder<TimeEventsScheduler> Log { get; } = new();

    /// <summary>Gets or sets what happens when an event starts its crumb.</summary>
    public Func<string, IServiceProvider, Task> OnStart { get; set; } = static (_, _) => Task.CompletedTask;

    /// <summary>Gets or sets the answer of the host to the question whether it takes calls.</summary>
    public Func<bool> OnTakesCalls { get; set; } = static () => true;

    bool ICrumbHostState.TakesCalls => OnTakesCalls();

    CancellationToken IHostApplicationLifetime.ApplicationStarted => CancellationToken.None;

    CancellationToken IHostApplicationLifetime.ApplicationStopping => _stopping.Token;

    CancellationToken IHostApplicationLifetime.ApplicationStopped => CancellationToken.None;

    /// <summary>Gets when the started occurrences were due, in the order of their start.</summary>
    public IEnumerable<string> Started => _starts.Select(static start => start.Occurrence.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));

    public IEnumerable<string> StartedCrumbs => _starts.Select(static start => start.Crumb).Distinct().Order(StringComparer.Ordinal);

    public IEnumerable<DateTime> Occurrences => _starts.Select(static start => start.Occurrence);

    /// <summary>Gets how long after its due time each occurrence started.</summary>
    public IEnumerable<TimeSpan> Delays => _starts.Select(static start => start.Time - start.Occurrence);

    /// <summary>Starts the scheduler as a host does it, and waits until it has looked at the clock for the first time.</summary>
    /// <param name="startedAt">The time when all services of the application have started, if that takes a while.</param>
    public async Task StartAsync(string? startedAt = null)
    {
        await _scheduler.StartingAsync(CancellationToken.None);
        await _scheduler.StartAsync(CancellationToken.None);

        if (startedAt is not null)
        {
            Clock.SetUtcNow(TestClock.Utc(startedAt));
        }

        await _scheduler.StartedAsync(CancellationToken.None);
        await Clock.WaitForPauseAsync();
    }

    /// <summary>Gives the signal of the stop, before the host stops its services.</summary>
    public void StopApplication() => _stopping.Cancel();

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _scheduler.StoppingAsync(cancellationToken);
        await _scheduler.StopAsync(cancellationToken);
        await _scheduler.StoppedAsync(cancellationToken);
    }

    /// <summary>Disposes the services without a stop, as a host does it after a start that failed.</summary>
    public ValueTask DisposeServicesAsync() => _services.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await StopAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await DisposeServicesAsync();
    }

    private EventModel<TimeEventAttribute, DateTime> CreateModel(TimeEventAttribute timeEvent)
    {
        return new()
        {
            CrumbKey = timeEvent.Cron,
            Event = timeEvent,
            Executor = (services, occurrence) =>
            {
                _starts.Enqueue((timeEvent.Cron, occurrence, Clock.Now));
                return OnStart(timeEvent.Cron, services);
            },
        };
    }

    public sealed class ScopedService : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
