using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using _42.Crumble.Testing;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Orleans;
using Orleans.Runtime;
using Orleans.Timers;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>
/// The polling of the volume <c>documents</c> with mocks around it. The test sends the ticks of its reminder and runs
/// the turns of its timer, and the polling keeps what the events start.
/// </summary>
internal sealed class TestPolling
{
    private readonly ConcurrentQueue<string> _starts = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly TestTimers _timers = new();
    private Mock<IPersistentState<VolumeEventPoolingState>> _state = null!;
    private VolumeEventPoolingGrain _grain = null!;

    public TestPolling(params EventModel<VolumeEventAttribute, string>[] events)
    {
        Reminders
            .Setup(static it => it.GetReminder(It.IsAny<GrainId>(), It.IsAny<string>()))
            .ReturnsAsync(() => HasReminder ? Mock.Of<IGrainReminder>() : null!);
        Reminders
            .Setup(static it => it.RegisterOrUpdateReminder(It.IsAny<GrainId>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .Callback((GrainId _, string name, TimeSpan due, TimeSpan period) =>
            {
                Calls.Enqueue($"register {name} {due} {period}");
                HasReminder = true;
            })
            .ReturnsAsync(Mock.Of<IGrainReminder>());

        Restart(events);
    }

    public TestVolume Volume { get; } = new("documents");

    /// <summary>Gets the clock of the silo.</summary>
    public FakeTimeProvider Clock { get; } = new();

    public VolumePoolingSettings Settings { get; } = new() { SettlingTime = TimeSpan.FromSeconds(30), PageSize = 3, IsTurnedOn = true };

    public LogRecorder<VolumeEventPoolingGrain> Log { get; } = new();

    public Mock<IReminderRegistry> Reminders { get; } = new();

    /// <summary>Gets or sets a value indicating whether the volume has its reminder.</summary>
    public bool HasReminder { get; set; }

    /// <summary>Gets the writes and reads of the state and the registrations of the reminder, in their order.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Gets or sets what happens when an event starts its crumb.</summary>
    public Func<Task> OnStart { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets or sets what happens before the state is stored.</summary>
    public Func<Task> OnWrite { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets or sets the state that the storage has.</summary>
    public VolumeEventPoolingState Stored { get; set; } = new(null);

    public bool HasNextTurn => _timers.IsDue;

    /// <summary>Gets the started crumbs in their order, each as "crumb path".</summary>
    public IEnumerable<string> Started => _starts;

    public static EventModel<VolumeEventAttribute, string> On(string? filter, string crumb = "crumb", bool synchronized = false)
    {
        return new()
        {
            CrumbKey = crumb,
            IsSingleAndSynchronized = synchronized,
            Event = new VolumeEventAttribute { VolumeKey = "documents", PathFilter = filter },

            // Restart() replaces it with the one that keeps the starts
            Executor = static (_, _) => Task.CompletedTask,
        };
    }

    /// <summary>Another silo takes the grain, with the events of its version of the application.</summary>
    public void Restart(params EventModel<VolumeEventAttribute, string>[] events) => Restart(Volume.Client, events);

    public void Restart(BlobServiceClient? client, params EventModel<VolumeEventAttribute, string>[] events)
    {
        EventModel<VolumeEventAttribute, string>[] models =
        [
            .. events.Select(model => model with
            {
                Executor = async (_, path) =>
                {
                    await OnStart();
                    _starts.Enqueue($"{model.CrumbKey} {path}");
                },
            }),
        ];

        _timers.Clear();
        _state = CreateState();
        _grain = new VolumeEventPoolingGrain(
            Mock.Of<IEventRegistry>(registry => registry.GetEvents<VolumeEventAttribute, string>() == models),
            Reminders.Object,
            _timers,
            _state.Object,
            Mock.Of<IGrainContext>(static context => context.GrainId == GrainId.Create("v", "VolumePooling:documents")),
            Mock.Of<IServiceProvider>(),
            Mock.Of<IOptionsMonitor<VolumePoolingSettings>>(monitor => monitor.CurrentValue == Settings),
            Mock.Of<IHostApplicationLifetime>(lifetime => lifetime.ApplicationStopping == _stopping.Token),
            Clock,
            Log,
            client);
    }

    /// <summary>Orleans moves the grain to another silo. Its state comes along from memory, whatever the storage has.</summary>
    public void Move(params EventModel<VolumeEventAttribute, string>[] events)
    {
        var (moved, state) = (_grain, _state.Object.State);
        var luggage = new TestMigration();
        moved.OnDehydrate(luggage);

        Restart(events);
        _state.Object.State = state;
        _grain.OnRehydrate(luggage);
    }

    /// <summary>Lets the time pass, for the silo and for the storage.</summary>
    public void Pass(TimeSpan time)
    {
        Clock.Advance(time);
        Volume.Clock.Advance(time);
    }

    public void Stop() => _stopping.Cancel();

    public Task StartAsync() => _grain.StartPooling();

    public Task<bool> IsPoolingAsync() => _grain.IsPooling();

    /// <summary>Sends a tick of the reminder, which only starts the timer.</summary>
    public Task TickAsync(TimeSpan? period = null)
    {
        return _grain.ReceiveReminder("VolumePooling", new TickStatus(default, period ?? Settings.PoolingInterval, default));
    }

    /// <summary>Runs one turn of the timer, which handles one page.</summary>
    public Task TurnAsync() => _timers.RunAsync();

    /// <summary>A tick of the reminder and all pages that follow it.</summary>
    public async Task SweepAsync()
    {
        await TickAsync();

        while (HasNextTurn)
        {
            await TurnAsync();
        }
    }

    /// <summary>The time of one interval passes, and then a sweep follows.</summary>
    public Task PassAndSweepAsync()
    {
        Pass(Settings.PoolingInterval);
        return SweepAsync();
    }

    private Mock<IPersistentState<VolumeEventPoolingState>> CreateState()
    {
        var state = new Mock<IPersistentState<VolumeEventPoolingState>>();
        state.SetupProperty(static it => it.State, Stored);
        state.Setup(static it => it.WriteStateAsync()).Returns(async () =>
        {
            Calls.Enqueue("write");
            await OnWrite();
            Stored = state.Object.State;
        });

        state.Setup(static it => it.ReadStateAsync()).Returns(() =>
        {
            Calls.Enqueue("read");
            state.Object.State = Stored;
            return Task.CompletedTask;
        });

        return state;
    }

    /// <summary>What an activation gives to the next one.</summary>
    private sealed class TestMigration : IDehydrationContext, IRehydrationContext
    {
        private readonly Dictionary<string, object?> _values = [];

        public IEnumerable<string> Keys => _values.Keys;

        public bool TryAddValue<T>(string key, T? value) => _values.TryAdd(key, value);

        public bool TryGetValue<T>(string key, [NotNullWhen(true)] out T? value)
        {
            var isThere = _values.TryGetValue(key, out var found);
            value = (T?)found;
            return isThere;
        }

        public void AddBytes(string key, ReadOnlySpan<byte> value) => throw new NotSupportedException();

        public void AddBytes<T>(string key, Action<T, IBufferWriter<byte>> valueWriter, T value) => throw new NotSupportedException();

        public bool TryGetBytes(string key, out ReadOnlySequence<byte> value) => throw new NotSupportedException();
    }

    /// <summary>The timer of the grain, which runs only when the test says so.</summary>
    private sealed class TestTimers : ITimerRegistry
    {
        private Timer? _timer;

        public bool IsDue => _timer?.IsDue == true;

        public void Clear() => _timer = null;

        public Task RunAsync()
        {
            var timer = _timer ?? throw new InvalidOperationException("The grain has no timer.");
            return timer.RunAsync();
        }

        public IGrainTimer RegisterGrainTimer<TState>(IGrainContext grainContext, Func<TState, CancellationToken, Task> callback, TState state, GrainTimerCreationOptions options)
        {
            if (_timer is { IsDisposed: false })
            {
                throw new InvalidOperationException("The grain has a timer already.");
            }

            return _timer = new Timer(() => callback(state, CancellationToken.None)) { IsDue = options.DueTime == TimeSpan.Zero };
        }

        public IDisposable RegisterTimer(IGrainContext grainContext, Func<object?, Task> callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            throw new NotSupportedException();
        }

        private sealed class Timer(Func<Task> callback) : IGrainTimer
        {
            public bool IsDue { get; set; }

            public bool IsDisposed { get; private set; }

            public Task RunAsync()
            {
                if (!IsDue)
                {
                    throw new InvalidOperationException("The timer of the grain is not due.");
                }

                IsDue = false;
                return callback();
            }

            public void Change(TimeSpan dueTime, TimeSpan period)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                IsDue = dueTime == TimeSpan.Zero;
            }

            public void Dispose()
            {
                IsDisposed = true;
                IsDue = false;
            }
        }
    }
}
