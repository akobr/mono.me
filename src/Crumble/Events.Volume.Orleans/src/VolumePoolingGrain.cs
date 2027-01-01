using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Storage;
using Orleans.Timers;

namespace _42.Crumble;

/// <summary>
/// Sweeps over one volume for the whole cluster and starts the crumbs of its new entities, without waiting for the
/// crumbs. This is what holds for every store: the reminder, the timer, the state, and the start of a crumb. The grain of
/// a store knows how to list a page, and what is new in it.
/// </summary>
/// <remarks>
/// The reminder only starts the timer, and each turn of the timer handles one page. A sweep can take longer than a call
/// may, and other calls get their turn between two pages.
/// </remarks>
/// <typeparam name="TState">What the store remembers. It must not change after it was stored.</typeparam>
internal abstract class VolumePoolingGrain<TState>(
    string store,
    IEventRegistry registry,
    IOptions<VolumeMap> map,
    IReminderRegistry reminders,
    ITimerRegistry timers,
    IPersistentState<TState> persistence,
    IGrainContext context,
    IServiceProvider services,
    IOptionsMonitor<VolumePoolingSettings> settings,
    IHostApplicationLifetime lifetime,
    ILogger logger)
    : IGrainBase, IRemindable, IGrainMigrationParticipant
{
    /// <summary>The start of each grain key, before the key of the volume.</summary>
    internal const string KeyPrefix = "VolumePooling:";

    private const string ReminderName = "VolumePooling";

    /// <summary>The name in a migration. Silos of two versions have to agree on it, so it is not the one of a member.</summary>
    private const string IsStoredKey = "_isStored";

    /// <summary>Runs as long as a sweep has a next page.</summary>
    private IGrainTimer? _timer;

    public IGrainContext GrainContext { get; } = context;

    protected string VolumeKey { get; } = GetVolumeKey(context);

    /// <summary>Gets where this silo has the volume, or <see langword="null"/> when it does not know it.</summary>
    protected VolumeRegistration? Registration { get; } = map.Value.Find(GetVolumeKey(context));

    /// <summary>Gets the crumbs of the volume, or none when this silo has the volume in another store.</summary>
    protected VolumeCrumb[] Crumbs { get; } = map.Value.Find(GetVolumeKey(context))?.Store == store ? [.. registry.GetVolumes()[GetVolumeKey(context)]] : [];

    /// <summary>
    /// Gets a value indicating whether the storage has the state. While it does not, no page may start its crumbs, or a
    /// crash could start those of several pages again.
    /// </summary>
    protected bool IsStored { get; private set; } = true;

    protected VolumePoolingSettings Settings => settings.Get(store);

    protected TState State => persistence.State;

    /// <summary>Gets a token that is cancelled when the silo begins to stop. Nothing may start a crumb then.</summary>
    protected CancellationToken Stopping => lifetime.ApplicationStopping;

    /// <summary>Gets or sets what the pages of the sweep had, for the log. It counts from zero after a restart.</summary>
    protected (int Listed, int Found, int Started) Count { get; set; }

    /// <summary>Gets a value indicating whether the silo has what the store needs to be listed.</summary>
    protected abstract bool HasStore { get; }

    /// <summary>Gets a value indicating whether the state has a first start.</summary>
    protected abstract bool IsBegun { get; }

    /// <summary>Gets a value indicating whether a sweep has to begin when the polling starts, and not only at the first tick.</summary>
    protected virtual bool IsSweepUrgent => false;

    /// <summary>Gets a value indicating whether this silo can poll the volume. Any silo of the cluster can get the grain.</summary>
    private bool IsAble => HasStore && Crumbs.Length > 0 && Settings.IsTurnedOn;

    /// <remarks>It changes nothing, because it can run in the middle of a page or of <see cref="StartPooling"/>.</remarks>
    public async Task<bool> IsPooling() => IsBegun && await HasReminderAsync();

    public async Task StartPooling()
    {
        // before the reminder, so that a start that fails halfway does not take older entities for new ones
        if (!IsBegun)
        {
            // asked before the write: after it, another activation that starts too can have registered the reminder
            var isLost = await HasReminderAsync();
            var before = persistence.State;

            try
            {
                await StoreAsync(Begin());

                if (isLost)
                {
                    LogLostState();
                }
            }
            catch (Exception exception)
            {
                // the storage does not have the start, so the next call begins again
                persistence.State = before;
                IsStored = true;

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

        if (IsSweepUrgent && IsAble)
        {
            StartSweep();
        }
    }

    public async Task ReceiveReminder(string reminderName, TickStatus status)
    {
        if (Registration is not null && Registration.Store != store)
        {
            // the reminder stays here too, for the silos that still have the volume in this store
            logger.LogInformation("The volume '{VolumeKey}' is in the {Store} now, and no longer in the {OldStore}. This polling of the old place does nothing.", VolumeKey, Registration.Store, store);
            return;
        }

        if (!IsAble)
        {
            // The reminder stays: this can be a silo of the old version during an update, and the ones that know the volume
            // would not register it again.
            logger.LogWarning("The volume '{VolumeKey}' is not polled, because its grain is on a silo that has no crumb for it or no volume events.", VolumeKey);
            return;
        }

        if (!IsBegun)
        {
            LogLostState();
            await StoreAsync(Begin());
        }

        StartSweep();

        if (status.Period != Settings.PoolingInterval)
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
        dehydrationContext.TryAddValue(IsStoredKey, IsStored);
    }

    public void OnRehydrate(IRehydrationContext rehydrationContext)
    {
        if (rehydrationContext.TryGetValue<bool>(IsStoredKey, out var isStored))
        {
            IsStored = isStored;
        }
    }

    /// <summary>Creates the state of the first start: what is in the volume now is not new.</summary>
    protected abstract TState Begin();

    /// <summary>
    /// Lists one page, starts its crumbs and stores what the next page needs. When the state is not stored yet, that comes
    /// first.
    /// </summary>
    /// <returns>Whether the sweep has another page.</returns>
    protected abstract Task<bool> HandlePageAsync();

    protected async Task StoreAsync(TState state)
    {
        persistence.State = state;
        IsStored = false;
        await persistence.WriteStateAsync();
        IsStored = true;
    }

    /// <summary>Starts a crumb for an entity. A crumb that cannot be started is an entry in the log, and nothing tries it again.</summary>
    /// <remarks>An exception means that the silo stops and the crumb has not started. So it can start after the next tick.</remarks>
    protected async Task StartCrumbAsync(EventModel<VolumeEventAttribute, string> model, string path)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.event", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("eventType", EventKeys.Volume);
            activity.AddTag("volumeKey", VolumeKey);
            activity.AddTag("path", path);
            activity.AddTag("crumbKey", model.CrumbKey);
        }

        string outcome;

        try
        {
            // the path is right only in this volume, so both travel along the chain of crumbs
            var crumbContext = OrleansCrumbExecutionContext.FromRequestContext();
            crumbContext.Properties[VolumeKeys.PropertyName] = VolumeKey;
            crumbContext.SetEvent(EventKeys.Volume, VolumeKey, path);
            await model.Executor(services, path);
            Count = Count with { Started = Count.Started + 1 };
            outcome = "success";
        }
        catch (Exception exception) when (!Stopping.IsCancellationRequested)
        {
            logger.LogError(exception, "Unable to start crumb of key '{CrumbKey}' for '{Path}' of the volume '{VolumeKey}'.", model.CrumbKey, path, VolumeKey);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            outcome = "failure";
        }

        // without the path, which would make a time series of each entity
        Telemetry.Events.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("eventType", EventKeys.Volume),
            new KeyValuePair<string, object?>("volumeKey", VolumeKey));
    }

    private static string GetVolumeKey(IGrainContext context)
    {
        // the key alone: the text of the whole id starts with the type of the grain
        var grainKey = context.GrainId.Key.ToString() ?? string.Empty;

        return grainKey.StartsWith(KeyPrefix, StringComparison.Ordinal) && grainKey.Length > KeyPrefix.Length
            ? grainKey[KeyPrefix.Length..]
            : throw new ArgumentException($"The grain key must be '{KeyPrefix}' followed by the key of a volume, but is '{grainKey}'.", nameof(context));
    }

    /// <summary>Starts the timer. A sweep that is still running goes on.</summary>
    private void StartSweep()
    {
        _timer ??= timers.RegisterGrainTimer(
            GrainContext,
            static (grain, _) => grain.TakeTurnAsync(),
            this,
            new GrainTimerCreationOptions { DueTime = TimeSpan.Zero, Period = Timeout.InfiniteTimeSpan, KeepAlive = true });
    }

    /// <summary>One turn of the timer: a page, and then the next turn when the sweep has another one.</summary>
    private async Task TakeTurnAsync()
    {
        var goesOn = false;

        try
        {
            goesOn = await HandlePageAsync();
        }
        catch (Exception exception) when (Stopping.IsCancellationRequested)
        {
            logger.LogInformation(exception, "The silo stops. A page of the volume '{VolumeKey}' is given up, and the next tick lists it again.", VolumeKey);
        }
        catch (Exception exception) when (exception is not InconsistentStateException)
        {
            // An InconsistentStateException is not caught: another activation has written the state, and Orleans ends this one.
            logger.LogWarning(exception, "Unable to finish a page of the volume '{VolumeKey}'. The next tick goes on from there.", VolumeKey);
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

    /// <summary>The reminder of a volume comes after its state, so one without the other means that the state is gone.</summary>
    private void LogLostState()
    {
        logger.LogWarning("The state of the volume '{VolumeKey}' is lost. Its crumbs start for the entities from now on.", VolumeKey);
    }

    private async Task<bool> HasReminderAsync()
    {
        return await reminders.GetReminder(GrainContext.GrainId, ReminderName) is not null;
    }

    private Task RegisterReminderAsync()
    {
        var interval = Settings.PoolingInterval;
        return reminders.RegisterOrUpdateReminder(GrainContext.GrainId, ReminderName, interval, interval);
    }
}
