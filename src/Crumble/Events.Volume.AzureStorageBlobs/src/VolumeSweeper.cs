using System.Diagnostics;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Sweeps over a volume and starts the crumbs of its new entities, without waiting for the crumbs. A sweep has a span of
/// time that is fixed when it begins, and the next one goes on at its end. So an entity belongs to one sweep by its time,
/// wherever its name is, and nothing has to be remembered for each entity.
/// </summary>
/// <remarks>It handles one page at a time. When the next one comes, and what a failure means, is the matter of the host.</remarks>
/// <param name="volumeKey">The key of the volume, which is the name of its container.</param>
/// <param name="crumbs">The crumbs of the volume.</param>
/// <param name="store">The place for the position.</param>
/// <param name="account">The client of the account with the container.</param>
/// <param name="settings">Are read for each page.</param>
/// <param name="start">Calls the executor of an event for a path, with the services that the host has for it.</param>
/// <param name="clock">The clock of the host. It counts only when the storage does not give its own time.</param>
/// <param name="logger">The logger of the host.</param>
/// <param name="host">Says whether the host takes calls now. Orleans needs none: a silo takes calls until it stops.</param>
internal sealed class VolumeSweeper(
    string volumeKey,
    IEnumerable<VolumeCrumb> crumbs,
    IVolumeSweepStore store,
    BlobServiceClient account,
    IOptionsMonitor<VolumePoolingSettings> settings,
    Func<EventModel<VolumeEventAttribute, string>, string, Task> start,
    TimeProvider clock,
    ILogger logger,
    ICrumbHostState? host = null)
{
    /// <summary>The client of Azure would try a storage that does not answer for ten minutes.</summary>
    public static readonly TimeSpan StorageTimeout = TimeSpan.FromMinutes(1);

    private readonly VolumeCrumb[] _crumbs = [.. crumbs];

    /// <summary>What the pages of the sweep had, for the log. It counts from zero after a restart.</summary>
    private (int Listed, int Found, int Started) _count;

    /// <summary>Whether the storage has the position. While it does not, no other page may start its crumbs.</summary>
    public bool IsStored { get; set; } = true;

    public bool HasCrumbs => _crumbs.Length > 0;

    private bool TakesCalls => host is not { TakesCalls: false };

    /// <summary>What is in the volume at this time is not new.</summary>
    public Task BeginAsync(DateTimeOffset time) => StoreAsync(new VolumePosition(GetWholeSecond(time)));

    public void LogLostState(Exception? exception = null)
    {
        logger.LogWarning(exception, "The state of the volume '{VolumeKey}' is lost. Its crumbs start for the entities from now on.", volumeKey);
    }

    public void LogFailure(Exception exception)
    {
        logger.LogWarning(exception, "Unable to finish a page of the volume '{VolumeKey}'. The next tick goes on from there.", volumeKey);
    }

    /// <summary>Starts the crumbs of one page and stores the position behind it.</summary>
    /// <param name="stopping">The stop of the host.</param>
    /// <returns>Whether the sweep has another page.</returns>
    /// <exception cref="OperationCanceledException">
    /// The host takes no calls any more, and the page is given up. The position does not move then, because it can still be
    /// written when no crumb can start, and the crumbs of the page would be lost.
    /// </exception>
    public async Task<bool> HandlePageAsync(CancellationToken stopping)
    {
        if (!IsStored)
        {
            await StoreAsync(store.Position!);
        }

        var (from, sweep) = store.Position!;
        var prefixes = sweep?.Prefixes ?? _crumbs.GetPrefixes();
        Page<BlobItem> page;

        try
        {
            page = await ListPageAsync(prefixes[0], sweep?.ContinuationToken, stopping);
        }
        catch (RequestFailedException exception) when (exception.Status == 400 && sweep?.ContinuationToken is not null)
        {
            logger.LogWarning(exception, "The storage refuses to go on with the listing of the volume '{VolumeKey}'. The sweep begins again, and crumbs that it has started start again.", volumeKey);
            await StoreAsync(new VolumePosition(from));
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
                logger.LogWarning("The volume '{VolumeKey}' is swept until {SweptUntil:u}, but its storage has {Now:u}. A clock was wrong.", volumeKey, from, now);

                // Not the present: maybe no sweep has looked at the entities that are younger than the settling time, and a start
                // twice is better than one that is lost.
                await StoreAsync(new VolumePosition(until));
                return false;
            }

            if (until <= from)
            {
                // the span of the last sweep ended less than one settling time ago
                return false;
            }
        }

        await StartCrumbsAsync(page.Values, from, until, stopping);

        var token = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
        var left = token is null ? prefixes[1..] : prefixes;

        if (left.Length > 0)
        {
            await StoreAsync(new VolumePosition(from, new RunningSweep(until, left, token)));
            return true;
        }

        await StoreAsync(new VolumePosition(until));

        logger.Log(
            _count.Found > 0 ? LogLevel.Information : LogLevel.Debug,
            "The volume '{VolumeKey}' is swept until {SweptUntil:u}: {Listed} entities listed, {Found} of them new or changed, {Started} crumbs started.",
            volumeKey,
            until,
            _count.Listed,
            _count.Found,
            _count.Started);

        return false;
    }

    /// <summary>The times of a storage are whole seconds, so an entity can seem to be older than it is by a part of one.</summary>
    private static DateTimeOffset GetWholeSecond(DateTimeOffset time) => new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private async Task<Page<BlobItem>> ListPageAsync(string prefix, string? continuationToken, CancellationToken stopping)
    {
        // a storage that does not answer would take the time of the shutdown from everything else
        using var timeout = new CancellationTokenSource(StorageTimeout, clock);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(stopping, timeout.Token);

        await using var pages = account
            .GetBlobContainerClient(volumeKey)
            .GetBlobsAsync(new GetBlobsOptions { Prefix = prefix, Traits = BlobTraits.Metadata }, cut.Token)
            .AsPages(continuationToken, settings.CurrentValue.PageSize)
            .GetAsyncEnumerator(cut.Token);

        // a listing has at least one page, which can be empty
        await pages.MoveNextAsync();
        return pages.Current;
    }

    private async Task StartCrumbsAsync(IEnumerable<BlobItem> blobs, DateTimeOffset from, DateTimeOffset until, CancellationToken stopping)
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
                    stopping.ThrowIfCancellationRequested();

                    if (!TakesCalls)
                    {
                        throw new OperationCanceledException("The host takes no calls of crumbs now.");
                    }

                    await StartCrumbAsync(crumb.Event, blob.Name, stopping);
                }
            }
        }

        bool IsInSpan(DateTimeOffset? time) => time >= from && time < until;
    }

    private async Task StartCrumbAsync(EventModel<VolumeEventAttribute, string> model, string blobPath, CancellationToken stopping)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.event", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("eventType", EventKeys.Volume);
            activity.AddTag("volumeKey", volumeKey);
            activity.AddTag("blobPath", blobPath);
            activity.AddTag("crumbKey", model.CrumbKey);
        }

        string outcome;

        try
        {
            // the path is right only in this volume, so both travel along the chain of crumbs
            var context = new CrumbExecutionContext();
            context.Properties[VolumeKeys.PropertyName] = volumeKey;
            context.SetEvent(EventKeys.Volume, volumeKey, blobPath);

            using (RunningCrumbContext.Enter(context))
            {
                await start(model, blobPath);
            }

            _count.Started++;
            outcome = "success";
        }
        catch (Exception exception) when (TakesCalls && !stopping.IsCancellationRequested)
        {
            logger.LogError(exception, "Unable to start crumb of key '{CrumbKey}' for '{BlobPath}' of the volume '{VolumeKey}'.", model.CrumbKey, blobPath, volumeKey);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            outcome = "failure";
        }

        // without the path, which would make a time series of each entity
        Telemetry.Events.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("eventType", EventKeys.Volume),
            new KeyValuePair<string, object?>("volumeKey", volumeKey));
    }

    private async Task StoreAsync(VolumePosition position)
    {
        store.Position = position;
        IsStored = false;
        await store.WriteAsync();
        IsStored = true;
    }
}
