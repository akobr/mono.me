using System.Diagnostics;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Reminders;
using Orleans.Storage;
using Orleans.Timers;

namespace _42.Crumble;

/// <summary>
/// Sweeps over a volume and starts the crumbs of its new entities, without waiting for the crumbs. A sweep has a span of
/// time that is fixed when it begins, and the next one goes on at its end. So an entity belongs to one sweep by its time,
/// wherever its name is, and nothing has to be remembered for each entity.
/// </summary>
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

    /// <summary>The client of Azure would try a storage that does not answer for ten minutes.</summary>
    private static readonly TimeSpan ListingTimeout = TimeSpan.FromMinutes(1);

    private readonly string _volumeKey = GetVolumeKey(context);
    private readonly VolumeCrumb[] _crumbs = [.. registry.GetVolumes()[GetVolumeKey(context)]];

    /// <summary>Runs as long as a sweep has a next page.</summary>
    private IGrainTimer? _timer;

    /// <summary>Whether the storage has the position. While it does not, no other page may start its crumbs.</summary>
    private bool _isStored = true;

    /// <summary>What the pages of the sweep had, for the log. It counts from zero after a restart.</summary>
    private (int Listed, int Found, int Started) _count;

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
            // asked before the write: after it, another activation that starts too can have registered the reminder
            var isLost = await HasReminderAsync();

            try
            {
                await BeginNowAsync();

                if (isLost)
                {
                    LogLostState();
                }
            }
            catch (Exception exception)
            {
                // the storage does not have the time, so the next call begins again
                persistence.State = new VolumeEventPoolingState(null);
                _isStored = true;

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
        if (client is null || _crumbs.Length == 0 || !settings.CurrentValue.IsTurnedOn)
        {
            // The reminder stays: this can be a silo of the old version during an update, and the ones that know the volume
            // would not register it again.
            logger.LogWarning("The volume '{VolumeKey}' is not polled, because its grain is on a silo that has no crumb for it or no volume events.", _volumeKey);
            return;
        }

        if (persistence.State.SweptUntil is null)
        {
            LogLostState();
            await BeginNowAsync();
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
        dehydrationContext.TryAddValue(nameof(_isStored), _isStored);
    }

    public void OnRehydrate(IRehydrationContext rehydrationContext)
    {
        if (rehydrationContext.TryGetValue<bool>(nameof(_isStored), out var isStored))
        {
            _isStored = isStored;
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

    /// <summary>The times of a storage are whole seconds, so an entity can seem to be older than it is by a part of one.</summary>
    private static DateTimeOffset GetWholeSecond(DateTimeOffset time) => new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    /// <summary>One turn of the timer: a page, and then the next turn when the sweep has another one.</summary>
    private async Task TakeTurnAsync()
    {
        var goesOn = false;

        try
        {
            goesOn = await HandlePageAsync();
        }
        catch (Exception exception) when (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogInformation(exception, "The silo stops. A page of the volume '{VolumeKey}' is given up, and the next tick lists it again.", _volumeKey);
        }
        catch (Exception exception) when (exception is not InconsistentStateException)
        {
            // An InconsistentStateException is not caught: another activation has written the state, and Orleans ends this one.
            logger.LogWarning(exception, "Unable to finish a page of the volume '{VolumeKey}'. The next tick goes on from there.", _volumeKey);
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

    /// <returns>Whether the sweep has another page.</returns>
    private async Task<bool> HandlePageAsync()
    {
        if (!_isStored)
        {
            await StoreAsync(persistence.State);
        }

        var from = persistence.State.SweptUntil!.Value;
        var sweep = persistence.State.Sweep;
        var prefixes = sweep?.Prefixes ?? _crumbs.GetPrefixes();
        Page<BlobItem> page;

        try
        {
            page = await ListPageAsync(prefixes[0], sweep?.ContinuationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 400 && sweep?.ContinuationToken is not null)
        {
            logger.LogWarning(exception, "The storage refuses to go on with the listing of the volume '{VolumeKey}'. The sweep begins again, and crumbs that it has started start again.", _volumeKey);
            await StoreAsync(new VolumeEventPoolingState(from));
            return false;
        }

        DateTimeOffset until;

        if (sweep is not null)
        {
            until = sweep.Until;
        }
        else
        {
            var now = page.GetRawResponse().Headers.Date ?? clock.GetUtcNow();
            until = GetWholeSecond(now - settings.CurrentValue.SettlingTime);
            _count = default;

            if (from > now)
            {
                logger.LogWarning("The volume '{VolumeKey}' is swept until {SweptUntil:u}, but its storage has {Now:u}. A clock was wrong.", _volumeKey, from, now);

                // Not the present: maybe no sweep has looked at the entities that are younger than the settling time, and a start
                // twice is better than one that is lost.
                await StoreAsync(new VolumeEventPoolingState(until));
                return false;
            }

            if (until <= from)
            {
                // the span of the last sweep ended less than one settling time ago
                return false;
            }
        }

        await StartCrumbsAsync(page.Values, from, until);

        var token = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
        var left = token is null ? prefixes[1..] : prefixes;

        if (left.Length > 0)
        {
            await StoreAsync(new VolumeEventPoolingState(from, new VolumeSweep(until, left, token)));
            return true;
        }

        await StoreAsync(new VolumeEventPoolingState(until));

        logger.Log(
            _count.Found > 0 ? LogLevel.Information : LogLevel.Debug,
            "The volume '{VolumeKey}' is swept until {SweptUntil:u}: {Listed} entities listed, {Found} of them new or changed, {Started} crumbs started.",
            _volumeKey,
            until,
            _count.Listed,
            _count.Found,
            _count.Started);

        return false;
    }

    private async Task<Page<BlobItem>> ListPageAsync(string prefix, string? continuationToken)
    {
        // The token of a timer is not cancelled when the silo stops. A storage that does not answer would take the time of
        // the shutdown from all other grains.
        using var timeout = new CancellationTokenSource(ListingTimeout, clock);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping, timeout.Token);

        await using var pages = client!
            .GetBlobContainerClient(_volumeKey)
            .GetBlobsAsync(new GetBlobsOptions { Prefix = prefix, Traits = BlobTraits.Metadata }, cut.Token)
            .AsPages(continuationToken, settings.CurrentValue.PageSize)
            .GetAsyncEnumerator(cut.Token);

        // a listing has at least one page, which can be empty
        await pages.MoveNextAsync();
        return pages.Current;
    }

    private async Task StartCrumbsAsync(IEnumerable<BlobItem> blobs, DateTimeOffset from, DateTimeOffset until)
    {
        foreach (var blob in blobs)
        {
            _count.Listed++;
            var isNew = IsInSpan(blob.Properties.CreatedOn);
            var isNewOrChanged = IsInSpan(blob.Properties.LastModified);

            if ((!isNew && !isNewOrChanged) || BlobStorage.IsFolder(blob.Metadata))
            {
                continue;
            }

            _count.Found++;

            foreach (var crumb in _crumbs)
            {
                if ((crumb.Event.IsSingleAndSynchronized ? isNewOrChanged : isNew) && crumb.Matches(blob.Name))
                {
                    // the page is given up, because the last silo can write a position when it can no longer start crumbs
                    lifetime.ApplicationStopping.ThrowIfCancellationRequested();
                    await StartCrumbAsync(crumb.Event, blob.Name);
                }
            }
        }

        bool IsInSpan(DateTimeOffset? time) => time >= from && time < until;
    }

    private async Task StartCrumbAsync(EventModel<VolumeEventAttribute, string> model, string blobPath)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.event", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("eventType", EventKeys.Volume);
            activity.AddTag("volumeKey", _volumeKey);
            activity.AddTag("blobPath", blobPath);
            activity.AddTag("crumbKey", model.CrumbKey);
        }

        string outcome;

        try
        {
            // the path is right only in this volume, so both travel along the chain of crumbs
            var context = new CrumbExecutionContext();
            context.Properties[VolumeKeys.PropertyName] = _volumeKey;
            context.SetEvent(EventKeys.Volume, _volumeKey, blobPath);

            using (RunningCrumbContext.Enter(context))
            {
                await model.Executor(services, blobPath);
            }

            _count.Started++;
            outcome = "success";
        }
        catch (Exception exception) when (!lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogError(exception, "Unable to start crumb of key '{CrumbKey}' for '{BlobPath}' of the volume '{VolumeKey}'.", model.CrumbKey, blobPath, _volumeKey);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            outcome = "failure";
        }

        // without the path, which would make a time series of each entity
        Telemetry.Events.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("eventType", EventKeys.Volume),
            new KeyValuePair<string, object?>("volumeKey", _volumeKey));
    }

    /// <summary>The reminder of a volume comes after its state, so one without the other means that the state is gone.</summary>
    private void LogLostState()
    {
        logger.LogWarning("The state of the volume '{VolumeKey}' is lost. Its crumbs start for the entities from now on.", _volumeKey);
    }

    /// <summary>What is in the volume now is not new.</summary>
    private Task BeginNowAsync() => StoreAsync(new VolumeEventPoolingState(GetWholeSecond(clock.GetUtcNow())));

    private async Task StoreAsync(VolumeEventPoolingState state)
    {
        persistence.State = state;
        _isStored = false;
        await persistence.WriteStateAsync();
        _isStored = true;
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
