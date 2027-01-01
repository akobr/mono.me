using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Reminders;
using Orleans.Timers;

namespace _42.Crumble;

/// <summary>
/// Polls a container. A sweep has a span of time that is fixed when it begins, and the next one goes on at its end. So a
/// blob belongs to one sweep by its time, wherever its name is, and nothing has to be remembered for each blob.
/// </summary>
internal sealed class VolumeEventPoolingGrain(
    IEventRegistry registry,
    IOptions<VolumeMap> map,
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
    : VolumePoolingGrain<VolumeEventPoolingState>(BlobStorage.StoreName, registry, map, reminders, timers, persistence, context, services, settings, lifetime, logger), IVolumeEventPoolingGrain
{
    /// <summary>The client of Azure would try a storage that does not answer for ten minutes.</summary>
    private static readonly TimeSpan ListingTimeout = TimeSpan.FromMinutes(1);

    protected override bool HasStore => client is not null;

    protected override bool IsBegun => State.SweptUntil is not null;

    protected override VolumeEventPoolingState Begin() => new(GetWholeSecond(clock.GetUtcNow()));

    protected override async Task<bool> HandlePageAsync()
    {
        if (!IsStored)
        {
            await StoreAsync(State);
        }

        var from = State.SweptUntil!.Value;
        var sweep = State.Sweep;
        var prefixes = sweep?.Prefixes ?? Crumbs.GetPrefixes();
        Page<BlobItem> page;

        try
        {
            page = await ListPageAsync(prefixes[0], sweep?.ContinuationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 400 && sweep?.ContinuationToken is not null)
        {
            logger.LogWarning(exception, "The storage refuses to go on with the listing of the volume '{VolumeKey}'. The sweep begins again, and crumbs that it has started start again.", VolumeKey);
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
            until = GetWholeSecond(now - Settings.SettlingTime);
            Count = default;

            if (from > now)
            {
                logger.LogWarning("The volume '{VolumeKey}' is swept until {SweptUntil:u}, but its storage has {Now:u}. A clock was wrong.", VolumeKey, from, now);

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
            Count.Found > 0 ? LogLevel.Information : LogLevel.Debug,
            "The volume '{VolumeKey}' is swept until {SweptUntil:u}: {Listed} entities listed, {Found} of them new or changed, {Started} crumbs started.",
            VolumeKey,
            until,
            Count.Listed,
            Count.Found,
            Count.Started);

        return false;
    }

    /// <summary>The times of a storage are whole seconds, so an entity can seem to be older than it is by a part of one.</summary>
    private static DateTimeOffset GetWholeSecond(DateTimeOffset time) => new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private async Task<Page<BlobItem>> ListPageAsync(string prefix, string? continuationToken)
    {
        // The token of a timer is not cancelled when the silo stops. A storage that does not answer would take the time of
        // the shutdown from all other grains.
        using var timeout = new CancellationTokenSource(ListingTimeout, clock);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(Stopping, timeout.Token);

        await using var pages = client!
            .GetBlobContainerClient(VolumeKey)
            .GetBlobsAsync(new GetBlobsOptions { Prefix = prefix, Traits = BlobTraits.Metadata }, cut.Token)
            .AsPages(continuationToken, Settings.PageSize)
            .GetAsyncEnumerator(cut.Token);

        // a listing has at least one page, which can be empty
        await pages.MoveNextAsync();
        return pages.Current;
    }

    private async Task StartCrumbsAsync(IEnumerable<BlobItem> blobs, DateTimeOffset from, DateTimeOffset until)
    {
        foreach (var blob in blobs)
        {
            Count = Count with { Listed = Count.Listed + 1 };
            var isNew = IsInSpan(blob.Properties.CreatedOn);
            var isNewOrChanged = IsInSpan(blob.Properties.LastModified);

            if ((!isNew && !isNewOrChanged) || BlobStorage.IsFolder(blob.Metadata))
            {
                continue;
            }

            Count = Count with { Found = Count.Found + 1 };

            foreach (var crumb in Crumbs)
            {
                if ((crumb.Event.IsSingleAndSynchronized ? isNewOrChanged : isNew) && crumb.Matches(blob.Name))
                {
                    // the page is given up, because the last silo can write a position when it can no longer start crumbs
                    Stopping.ThrowIfCancellationRequested();
                    await StartCrumbAsync(crumb.Event, blob.Name);
                }
            }
        }

        bool IsInSpan(DateTimeOffset? time) => time >= from && time < until;
    }
}
