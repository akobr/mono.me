using System.Collections.Concurrent;
using System.Globalization;
using _42.Crumble.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Orleans;
using Orleans.Runtime;
using Orleans.Timers;

namespace _42.Crumble.Events.Time.Orleans.UnitTests;

/// <summary>
/// The scheduler of the time events with mocks around it. It keeps what the events start, and the test sends the
/// ticks of its reminder. All times are UTC.
/// </summary>
internal sealed class TestScheduler
{
    private readonly ConcurrentQueue<(string Crumb, DateTime Occurrence)> _starts = new();
    private readonly Mock<IPersistentState<SchedulerState>> _state = new();
    private readonly Mock<IManagementGrain> _management = new();
    private readonly TimeEventsSchedulerGrain _grain;

    /// <summary>Creates a scheduler with an event for each of <paramref name="crons"/>, whose crumb has the CRON as its key.</summary>
    /// <param name="crons">The CRON expressions of the events.</param>
    public TestScheduler(params string[] crons)
        : this([.. crons.Select(static cron => new TimeEventAttribute(cron))])
    {
        // no operation
    }

    public TestScheduler(params TimeEventAttribute[] events)
    {
        _state.SetupProperty(static it => it.State, new SchedulerState(null));
        _state.Setup(static it => it.WriteStateAsync()).Returns(() =>
        {
            Calls.Enqueue("write");
            return OnWrite();
        });

        _state.Setup(static it => it.ReadStateAsync()).Returns(() =>
        {
            Calls.Enqueue("read");
            LastTick = StoredTick;
            return Task.CompletedTask;
        });

        Reminders
            .Setup(static it => it.RegisterOrUpdateReminder(It.IsAny<GrainId>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .Callback(() => Calls.Enqueue("register"))
            .ReturnsAsync(Mock.Of<IGrainReminder>());

        _management
            .Setup(static it => it.GetDetailedHosts(true))
            .Returns(() => Task.FromResult(ClusterUpSince.Select(static time => new MembershipEntry { StartTime = time }).ToArray()));

        _grain = new TimeEventsSchedulerGrain(
            Mock.Of<IEventRegistry>(registry => registry.GetEvents<TimeEventAttribute, DateTime>() == events.Select(CreateModel).ToArray()),
            Reminders.Object,
            _state.Object,
            Mock.Of<IGrainContext>(),
            Mock.Of<IGrainFactory>(factory => factory.GetGrain<IManagementGrain>(0, null) == _management.Object),
            Mock.Of<IServiceProvider>(),
            Mock.Of<IOptionsMonitor<TimeEventsSettings>>(monitor => monitor.CurrentValue == Settings),
            Clock,
            Log);
    }

    public TimeEventsSettings Settings { get; } = new();

    public FakeTimeProvider Clock { get; } = new();

    public LogRecorder<TimeEventsSchedulerGrain> Log { get; } = new();

    public Mock<IReminderRegistry> Reminders { get; } = new();

    /// <summary>Gets the writes and reads of the state and the registrations of the reminder, in their order.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Gets or sets what happens when an event starts its crumb.</summary>
    public Func<string, Task> OnStart { get; set; } = static _ => Task.CompletedTask;

    public Func<Task> OnWrite { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets or sets the start times of the silos that are active.</summary>
    public IEnumerable<DateTime> ClusterUpSince { get; set; } = [];

    public DateTime? LastTick
    {
        get => _state.Object.State.LastSchedulingAt;
        set => _state.Object.State = new SchedulerState(value);
    }

    /// <summary>Gets or sets the last tick that the scheduler finds when it reads its state again.</summary>
    public DateTime? StoredTick { get; set; }

    public bool AskedForSilos => _management.Invocations.Count > 0;

    /// <summary>Gets when the started occurrences were due, in the order of their start.</summary>
    public IEnumerable<string> Started => _starts.Select(static start => start.Occurrence.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));

    public IEnumerable<string> StartedCrumbs => _starts.Select(static start => start.Crumb).Distinct().Order(StringComparer.Ordinal);

    public IEnumerable<DateTime> Occurrences => _starts.Select(static start => start.Occurrence);

    public static DateTime Utc(string time)
    {
        return DateTime.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    public Task StartAsync() => _grain.StartScheduling();

    public Task<bool> IsSchedulingAsync() => _grain.IsScheduling();

    /// <summary>Sends the tick that is planned for <paramref name="planned"/>.</summary>
    /// <param name="planned">The time when the tick should come.</param>
    /// <param name="late">How late it comes.</param>
    /// <param name="period">The period of the reminder, by default the one of the settings.</param>
    /// <returns>A task that completes when the scheduler has handled the tick.</returns>
    public Task TickAsync(string planned, TimeSpan late = default, TimeSpan? period = null)
    {
        var every = period ?? Settings.SchedulingInterval;
        var time = Utc(planned);

        return _grain.ReceiveReminder("TimeEventsScheduling", new TickStatus(time - (every * 1000), every, time + late));
    }

    private EventModel<TimeEventAttribute, DateTime> CreateModel(TimeEventAttribute timeEvent)
    {
        return new()
        {
            CrumbKey = timeEvent.Cron,
            Event = timeEvent,
            Executor = (_, occurrence) =>
            {
                _starts.Enqueue((timeEvent.Cron, occurrence));
                return OnStart(timeEvent.Cron);
            },
        };
    }
}
