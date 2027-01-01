using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Reminders;
using Orleans.Storage;
using Orleans.Timers;

namespace _42.Crumble;

/// <summary>Lets a <see cref="VolumeSweeper"/> work for the whole cluster, and keeps its position in the grain storage.</summary>
/// <remarks>
/// The reminder only starts the timer, and each turn of the timer handles one page. A sweep can take longer than a call
/// may, and other calls get their turn between two pages.
/// </remarks>
internal sealed class VolumeEventPoolingGrain(
    IEventRegistry registry,
    IReminderRegistry reminders,
    ITimerRegistry timers,
    [PersistentState("pooling")] IPersistentState<VolumeEventPoolingState> persistence,
    IGrainContext context,
    IServiceProvider services,
    IOptionsMonitor<VolumePoolingSettings> settings,
    IHostApplicationLifetime lifetime,
    [FromKeyedServices(ReminderTimeProviderNames.Reminders)] TimeProvider clock,
    ILogger<VolumeEventPoolingGrain> logger,
    BlobServiceClient? client = null)
    : IGrainBase, IVolumeEventPoolingGrain, IRemindable, IGrainMigrationParticipant
{
    /// <summary>The start of each grain key, before the key of the volume.</summary>
    internal const string KeyPrefix = "VolumePooling:";

    private const string ReminderName = "VolumePooling";

    /// <summary>What an activation passes on to the next one. During an update the two can be of different versions.</summary>
    private const string IsStoredKey = "_isStored";

    private readonly string _volumeKey = GetVolumeKey(context);

    /// <summary>It gets no page on a silo without a client, where the grain can be too.</summary>
    private readonly VolumeSweeper _sweeper = new(
        GetVolumeKey(context),
        registry.GetVolumes()[GetVolumeKey(context)],
        new VolumeEventPoolingStore(persistence),
        client!,
        settings,
        (model, blobPath) => model.Executor(services, blobPath),
        clock,
        logger);

    /// <summary>Runs as long as a sweep has a next page.</summary>
    private IGrainTimer? _timer;

    public IGrainContext GrainContext { get; } = context;

    /// <remarks>It changes nothing, because it can run in the middle of a page or of <see cref="StartPooling"/>.</remarks>
    public async Task<bool> IsPooling()
    {
        return persistence.State.SweptUntil is not null && await HasReminderAsync();
    }

    public async Task StartPooling()
    {
        // before the reminder, so that a start that fails halfway does not take older entities for new ones
        if (persistence.State.SweptUntil is null)
        {
            // The reminder comes after the state, so one without the other means that the state is lost. It is asked before the
            // write: after it, another activation that starts too can have registered the reminder.
            var isLost = await HasReminderAsync();

            try
            {
                await _sweeper.BeginAsync(clock.GetUtcNow());

                if (isLost)
                {
                    _sweeper.LogLostState();
                }
            }
            catch (Exception exception)
            {
                // the storage does not have the time, so the next call begins again
                persistence.State = new VolumeEventPoolingState(null);
                _sweeper.IsStored = true;

                if (exception is not InconsistentStateException)
                {
                    throw;
                }

                // silos that start at the same time can have a grain each for a moment, and the other one was first
                await persistence.ReadStateAsync();
            }
        }

        // registering it again would move the next tick, and each silo that starts comes here
        if (!await HasReminderAsync())
        {
            await RegisterReminderAsync();
        }
    }

    public async Task ReceiveReminder(string reminderName, TickStatus status)
    {
        if (client is null || !_sweeper.HasCrumbs || !settings.CurrentValue.IsTurnedOn)
        {
            // The reminder stays: this can be a silo of the old version during an update, and the ones that know the volume
            // would not register it again.
            logger.LogWarning("The volume '{VolumeKey}' is not polled, because its grain is on a silo that has no crumb for it or no volume events.", _volumeKey);
            return;
        }

        if (persistence.State.SweptUntil is null)
        {
            _sweeper.LogLostState();
            await _sweeper.BeginAsync(clock.GetUtcNow());
        }

        // a sweep that is still running goes on
        _timer ??= timers.RegisterGrainTimer(
            GrainContext,
            static (grain, _) => grain.TakeTurnAsync(),
            this,
            new GrainTimerCreationOptions { DueTime = TimeSpan.Zero, Period = Timeout.InfiniteTimeSpan, KeepAlive = true });

        if (status.Period != settings.CurrentValue.PoolingInterval)
        {
            await RegisterReminderAsync();
        }
    }

    /// <remarks>
    /// Orleans moves a grain with a waiting call to another silo when its own one stops. The state comes along from memory,
    /// so the next activation has to know whether the storage has it too.
    /// </remarks>
    public void OnDehydrate(IDehydrationContext dehydrationContext)
    {
        dehydrationContext.TryAddValue(IsStoredKey, _sweeper.IsStored);
    }

    public void OnRehydrate(IRehydrationContext rehydrationContext)
    {
        if (rehydrationContext.TryGetValue<bool>(IsStoredKey, out var isStored))
        {
            _sweeper.IsStored = isStored;
        }
    }

    private static string GetVolumeKey(IGrainContext context)
    {
        // the key alone: the text of the whole id starts with the type of the grain
        var grainKey = context.GrainId.Key.ToString() ?? string.Empty;

        return grainKey.StartsWith(KeyPrefix, StringComparison.Ordinal) && grainKey.Length > KeyPrefix.Length
            ? grainKey[KeyPrefix.Length..]
            : throw new ArgumentException($"The grain key must be '{KeyPrefix}' followed by the key of a volume, but is '{grainKey}'.", nameof(context));
    }

    /// <summary>One turn of the timer: a page, and then the next turn when the sweep has another one.</summary>
    private async Task TakeTurnAsync()
    {
        var goesOn = false;

        try
        {
            // the token of a timer is not cancelled when the silo stops
            goesOn = await _sweeper.HandlePageAsync(lifetime.ApplicationStopping);
        }
        catch (Exception exception) when (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogInformation(exception, "The silo stops. A page of the volume '{VolumeKey}' is given up, and the next tick lists it again.", _volumeKey);
        }
        catch (Exception exception) when (exception is not InconsistentStateException)
        {
            // An InconsistentStateException is not caught: another activation has written the state, and Orleans ends this one.
            _sweeper.LogFailure(exception);
        }
        finally
        {
            if (goesOn)
            {
                _timer?.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

    private async Task<bool> HasReminderAsync()
    {
        return await reminders.GetReminder(GrainContext.GrainId, ReminderName) is not null;
    }

    private Task RegisterReminderAsync()
    {
        var interval = settings.CurrentValue.PoolingInterval;
        return reminders.RegisterOrUpdateReminder(GrainContext.GrainId, ReminderName, interval, interval);
    }
}
