using System.Collections.Concurrent;
using _42.Crumble.Testing;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>
/// The application <c>shop</c> in one process, whose crumbs listen to volumes in memory. The test moves the clock, and the
/// application keeps what the events start.
/// </summary>
internal sealed class TestApplication : ICrumbHostState, IAsyncDisposable
{
    private readonly ConcurrentQueue<string> _starts = new();
    private readonly EventModel<VolumeEventAttribute, string>[] _events;
    private IHost? _host;
    private Action<VolumePoolingSettings> _configure = static settings =>
    {
        settings.PoolingInterval = TimeSpan.FromMinutes(10);
        settings.SettlingTime = TimeSpan.FromSeconds(30);
        settings.PageSize = 3;
    };

    public TestApplication(params EventModel<VolumeEventAttribute, string>[] events)
    {
        _events =
        [
            .. events.Select(model => model with
            {
                Executor = async (services, path) =>
                {
                    await OnStart(services);
                    _starts.Enqueue($"{model.CrumbKey} {path}");
                },
            }),
        ];
        Positions = new TestPositions(Volume);
    }

    public TestVolume Volume { get; } = new("documents");

    public TestPositions Positions { get; }

    /// <summary>Gets the clock of the application.</summary>
    public TestClock Clock { get; } = new();

    public LogRecorder<VolumeEventsService> Log { get; } = new();

    public bool TakesCalls { get; set; } = true;

    /// <summary>Gets or sets what happens when an event starts its crumb, with the services that the crumb gets.</summary>
    public Func<IServiceProvider, Task> OnStart { get; set; } = static _ => Task.CompletedTask;

    /// <summary>Gets or sets what the test adds to the services.</summary>
    public Action<IServiceCollection> OnRegister { get; set; } = static _ => { };

    /// <summary>Gets the started crumbs in their order, each as "crumb path".</summary>
    public IEnumerable<string> Started => _starts;

    /// <summary>Gets the position of the volume <c>documents</c> in the storage.</summary>
    public string? Stored => Positions.Blobs.GetValueOrDefault("shop/documents.json");

    public static EventModel<VolumeEventAttribute, string> On(string volume, string? filter = null, string crumb = "crumb") => new()
    {
        CrumbKey = crumb,
        Event = new VolumeEventAttribute { VolumeKey = volume, PathFilter = filter },

        // the application replaces it with the one that keeps the starts
        Executor = static (_, _) => Task.CompletedTask,
    };

    /// <summary>Starts the application, or starts it again after a stop.</summary>
    public async Task StartAsync()
    {
        Clock.ForgetWaits();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = "shop" });
        builder.Services
            .AddSingleton<ICrumbHostState>(this)
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton<ILogger<VolumeEventsService>>(Log)
            .AddSingleton(Volume.Client)
            .AddCrumbleCore()
            .Configure<EventRegistryOptions>(registry =>
            {
                foreach (var model in _events)
                {
                    registry.RegisterEvent(model);
                }
            })
            .AddVolumePolling(settings => _configure(settings));
        OnRegister(builder.Services);

        _host = builder.Build();
        await _host.StartAsync();
    }

    /// <summary>Starts the application and waits for the end of what it does at its start.</summary>
    public async Task<TimeSpan> StartAndWaitAsync()
    {
        await StartAsync();
        return await Clock.NextWaitAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            await _host.StopAsync(cancellationToken);
            _host.Dispose();
            _host = null;
        }
    }

    /// <summary>Gives the signal of the stop, before the host stops its services.</summary>
    public void SignalStop() => _host!.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

    /// <summary>Disposes the host as it is after a start that failed.</summary>
    public void DisposeWithoutStop()
    {
        _host?.Dispose();
        _host = null;
    }

    /// <summary>Changes the settings while the application runs.</summary>
    public void Change(Action<VolumePoolingSettings> change)
    {
        _configure += change;
        _host?.Services.GetRequiredService<IOptionsMonitorCache<VolumePoolingSettings>>().Clear();
    }

    /// <summary>Lets the time pass, for the application and for the storage.</summary>
    public void Pass(TimeSpan time)
    {
        Volume.Clock.Advance(time);
        Clock.Advance(time);
    }

    /// <summary>Lets the time of one interval pass, and waits for the end of the sweep.</summary>
    /// <returns>The time until the next sweep.</returns>
    public Task<TimeSpan> PassAndSweepAsync()
    {
        Pass(TimeSpan.FromMinutes(10));
        return Clock.NextWaitAsync();
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
