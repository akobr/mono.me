using System.Collections.Concurrent;
using System.IO.Abstractions;
using _42.Crumble.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Orleans;
using Orleans.Runtime;
using Orleans.Timers;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>
/// The polling of the volume <c>documents</c> with mocks around it. The test sends the ticks of its reminder and runs
/// the turns of its timer, and the polling keeps what the events start.
/// </summary>
internal sealed class TestPolling
{
    private readonly ConcurrentQueue<string> _starts = new();
    private readonly TestTimers _timers = new();

    // a mock takes some milliseconds, and the random tests restart thousands of times
    private readonly IGrainContext _context = Mock.Of<IGrainContext>(static context => context.GrainId == GrainId.Create("v", "VolumePooling:documents"));
    private readonly IServiceProvider _services = Mock.Of<IServiceProvider>();
    private readonly Mock<IHostApplicationLifetime> _lifetime = new();
    private readonly Mock<IOptionsMonitor<VolumePoolingSettings>> _settings = new();
    private CancellationTokenSource _stopping = new();
    private FileVolumeEventPoolingGrain _grain = null!;
    private string[] _parts = [];

    public TestPolling(params EventModel<VolumeEventAttribute, string>[] events)
    {
        Folder = new TestFolder(Clock);
        Map.Add(new VolumeRegistration("documents", FileStorage.StoreName, Folder.Root));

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

        _lifetime.Setup(static it => it.ApplicationStopping).Returns(() => _stopping.Token);
        _settings.Setup(static it => it.Get(FileStorage.StoreName)).Returns(Settings);
        Restart(events);
    }

    public TestFolder Folder { get; }

    /// <summary>Gets the clock of the silo and of the files.</summary>
    public FakeTimeProvider Clock { get; } = new();

    public VolumePoolingSettings Settings { get; } = new() { SettlingTime = TimeSpan.FromSeconds(30), PageSize = 1_000, IsTurnedOn = true };

    /// <summary>Gets or sets the stores of the volumes, as the silo that takes the grain next has them.</summary>
    public VolumeMap Map { get; set; } = new();

    public LogRecorder<FileVolumeEventPoolingGrain> Log { get; } = new();

    /// <summary>Gets the warnings, which a test without a problem does not have.</summary>
    public IEnumerable<string> Warnings => Log.Entries.Where(static entry => entry.StartsWith("Warning: ", StringComparison.Ordinal)).Select(static entry => entry["Warning: ".Length..]);

    public Mock<IReminderRegistry> Reminders { get; } = new();

    /// <summary>Gets or sets a value indicating whether the volume has its reminder.</summary>
    public bool HasReminder { get; set; }

    /// <summary>Gets the writes and reads of the state, the registrations of the reminder and the started crumbs, in their order.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Gets or sets what happens when an event starts its crumb.</summary>
    public Func<string, Task> OnStart { get; set; } = static _ => Task.CompletedTask;

    /// <summary>Gets or sets what happens before the state is stored.</summary>
    public Func<Task> OnWrite { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets or sets the state that the storage has.</summary>
    public FileVolumeEventPoolingState Stored { get; set; } = new(Parts: null);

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

    /// <summary>Creates a polling that has listed its volume once, so that each file from now on is new.</summary>
    public static async Task<TestPolling> CreateStartedAsync(params EventModel<VolumeEventAttribute, string>[] events)
    {
        var polling = new TestPolling(events);
        await polling.StartAndSweepAsync();
        polling.Calls.Clear();
        return polling;
    }

    /// <summary>Another silo takes the grain, with the events of its version of the application.</summary>
    public void Restart(params EventModel<VolumeEventAttribute, string>[] events) => Restart(Folder.View, events);

    public void Restart(IFileSystem? fileSystem, params EventModel<VolumeEventAttribute, string>[] events)
    {
        EventModel<VolumeEventAttribute, string>[] models =
        [
            .. events.Select(model => model with
            {
                Executor = async (_, path) =>
                {
                    await OnStart(path);
                    _starts.Enqueue($"{model.CrumbKey} {path}");
                    Calls.Enqueue($"start {model.CrumbKey} {path}");
                },
            }),
        ];

        var registry = new EventRegistry(Options.Create(new EventRegistryOptions()));
        Array.ForEach(models, model => registry.RegisterEvent(model));
        _parts = registry.GetVolumes()["documents"].GetParts();
        _stopping = new CancellationTokenSource();
        _timers.Clear();
        _grain = new FileVolumeEventPoolingGrain(
            registry,
            Options.Create(Map),
            Reminders.Object,
            _timers,
            CreateState().Object,
            _context,
            _services,
            _settings.Object,
            _lifetime.Object,
            Clock,
            Log,
            fileSystem);
    }

    public void Pass(TimeSpan time) => Clock.Advance(time);

    /// <summary>The silo of the grain begins to stop.</summary>
    public void Stop() => _stopping.Cancel();

    /// <summary>A silo starts the polling, with the parts of its crumbs.</summary>
    /// <param name="parts">The parts, or none for the ones of the silo that has the grain.</param>
    public Task StartAsync(params string[] parts) => _grain.StartPooling(parts.Length > 0 ? parts : _parts);

    public Task<bool> IsPoolingAsync(params string[] parts) => _grain.IsPooling(parts.Length > 0 ? parts : _parts);

    /// <summary>Sends a tick of the reminder, which only starts the timer.</summary>
    public Task TickAsync(TimeSpan? period = null)
    {
        return _grain.ReceiveReminder("VolumePooling", new TickStatus(default, period ?? Settings.PoolingInterval, default));
    }

    /// <summary>Runs one turn of the timer, which handles one page.</summary>
    public Task TurnAsync() => _timers.RunAsync();

    /// <summary>Runs the timer until it has no next turn.</summary>
    public async Task FinishAsync()
    {
        while (HasNextTurn)
        {
            await TurnAsync();
        }
    }

    /// <summary>A silo starts the polling, and the sweep that it begins comes to its end.</summary>
    public async Task StartAndSweepAsync(params string[] parts)
    {
        await StartAsync(parts);
        await FinishAsync();
    }

    /// <summary>A tick of the reminder and all pages that follow it.</summary>
    public async Task SweepAsync()
    {
        await TickAsync();
        await FinishAsync();
    }

    /// <summary>The time of one interval passes, and then a sweep follows.</summary>
    public Task PassAndSweepAsync()
    {
        Pass(Settings.PoolingInterval);
        return SweepAsync();
    }

    private Mock<IPersistentState<FileVolumeEventPoolingState>> CreateState()
    {
        var state = new Mock<IPersistentState<FileVolumeEventPoolingState>>();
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
}
