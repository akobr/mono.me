using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The deliveries of a view's events to a webhook or to Event Grid, one message of the delivery queue at a time (spec
// 424-49, sections 8.4 and 9), with a cursor per sink and view that is written only with the ETag of its read:
//   1. the webhook (a point read) and the cursor; a webhook that is gone, disabled or no longer takes the view, or Event
//      Grid without a topic, ends the message; the first signal that reaches a sink stores its cursor at the events it
//      names, and a signal that names earlier events lowers it, whatever order the first signals arrive in;
//   2. a signal while a retry waits (RetryAt in the future) ends, the retry delivers its events; a retry whose attempt is
//      not the cursor's is stale and ends, handing on the head when the page's retries are over; a webhook enabled again
//      or given a new URL since its page failed starts the page's attempts over, at once;
//   3. up to MaxEventsPerDelivery events after the cursor and up to the message's head, of the webhook's types; a log that
//      shows fewer (a replica behind) gets the message again after a short delay, which is no failure; events that are
//      gone count as a failed delivery and the cursor moves to the oldest one kept, also a gap that a page ended at
//      (events that expired before older ones), after the page's events were delivered;
//   4. a page without an event of the webhook's types only moves the cursor;
//   5. a webhook gets the page as a signed JSON array (Standard Webhooks), Event Grid as CloudEvents; while a webhook is
//      paused after a timeout, its pages are not sent and count as failed attempts, so a receiver that does not answer
//      holds no more workers of the shared queue;
//   6. a delivered page moves the cursor (and clears the webhook's failures), and the next page is signalled at once; 410
//      disables the webhook; any other failure schedules a retry after 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, 6 h, 12 h
//      up to Webhooks:MaxAttempts (the retry is queued before the cursor is written), after which the page counts as a
//      failed delivery (for Event Grid: an error log) and the cursor moves past it; Webhooks:DisableAfterFailedDeliveries
//      failed deliveries in a row disable the webhook;
//   7. a cursor another worker wrote first (412) stops this one, which sends its message again as a signal, so its head
//      is still delivered.
// Failures of the platform (Cosmos DB, the vault, the queue) are not the receiver's: they throw, and the queue retries the
// message. Events never carry ViaClient, a webhook gets the actor only with IncludeActor, Event Grid never.
public sealed class ChangeEventDeliverer
{
    // How long a webhook whose receiver did not answer in time is not connected to: its other pages (other views, older
    // retries) fail at once in the meantime instead of each holding a worker for the whole timeout. Shorter than the first
    // retry (30 s), so the page that timed out is tried again on its own schedule.
    public static readonly TimeSpan PauseAfterTimeout = TimeSpan.FromSeconds(20);

    // A user's write of the webhook met the delivery's: read it again and apply the delivery's change once more.
    private const int MaxEndpointWrites = 3;

    // Another worker stored or lowered the cursor's start between the read and the write: read it again.
    private const int MaxCursorStarts = 3;

    private readonly IWebhookEndpointStore _endpoints;
    private readonly IChangeEventCursorStore _cursors;
    private readonly IChangeEventLog _log;
    private readonly IChangeEventDeliveryQueue _queue;
    private readonly WebhookService _webhooks;
    private readonly IWebhookSender _sender;
    private readonly IChangeEventGridSink? _eventGrid;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChangeEventDeliverer> _logger;

    public ChangeEventDeliverer(
        IWebhookEndpointStore endpoints,
        IChangeEventCursorStore cursors,
        IChangeEventLog log,
        IChangeEventDeliveryQueue queue,
        WebhookService webhooks,
        IWebhookSender sender,
        IOptions<ChangeEventsOptions> options,
        IChangeEventGridSink? eventGrid = null,
        TimeProvider? timeProvider = null,
        ILogger<ChangeEventDeliverer>? logger = null)
    {
        _endpoints = endpoints;
        _cursors = cursors;
        _log = log;
        _queue = queue;
        _webhooks = webhooks;
        _sender = sender;
        _eventGrid = eventGrid;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ChangeEventDeliverer>.Instance;
    }

    private ChangeEventWebhookOptions Webhooks => _options.Value.Webhooks ?? new ChangeEventWebhookOptions();

    // The events as a sink receives them: never ViaClient, the rest of the actor only when the sink takes it.
    public static IReadOnlyList<ChangeCloudEvent> PrepareForDelivery(IReadOnlyList<ChangeCloudEvent> events, bool includeActor)
    {
        ArgumentNullException.ThrowIfNull(events);

        return events
            .Select(change => change.Data.Actor is not { } actor
                ? change
                : change with { Data = change.Data with { Actor = includeActor ? actor with { ViaClient = null } : null } })
            .ToList();
    }

    public async Task<ChangeEventDeliveryOutcome> DeliverAsync(ChangeEventDeliveryMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        WebhookEndpoint? endpoint = null;

        if (message.Sink == ChangeEventSink.Webhook)
        {
            endpoint = message.WebhookId is { } id
                ? await _endpoints.GetAsync(message.Organization, message.Project, id, cancellationToken)
                : null;

            if (endpoint is null || !endpoint.Enabled || !endpoint.Covers(message.View))
            {
                _logger.LogDebug("The delivery {Message} was dropped: the webhook is gone, disabled or does not take the view.", message);
                return ChangeEventDeliveryOutcome.Dropped;
            }
        }
        else if (message.Sink != ChangeEventSink.EventGrid || _eventGrid is null)
        {
            _logger.LogWarning("The delivery {Message} was dropped: the deployment has no Event Grid topic (ChangeEvents:EventGrid:Endpoint).", message);
            return ChangeEventDeliveryOutcome.Dropped;
        }

        return await RunAsync(message, endpoint, cancellationToken);
    }

    private static string Describe(WebhookEndpoint? endpoint)
    {
        return endpoint is null ? "Event Grid" : $"webhook {endpoint.Id} at {endpoint.UrlHost} ({endpoint.UrlFingerprint})";
    }

    private static long GetSequence(ChangeCloudEvent change)
    {
        return ChangeEventSequence.TryParse(change.Sequence, out var sequence)
            ? sequence
            : throw new InvalidOperationException($"The event {change.Id} of the log has no sequence.");
    }

    private async Task<ChangeEventDeliveryOutcome> RunAsync(ChangeEventDeliveryMessage message, WebhookEndpoint? endpoint, CancellationToken cancellationToken)
    {
        var key = endpoint is null
            ? ChangeEventCursorKey.EventGrid(message.Organization, message.Project, message.View)
            : ChangeEventCursorKey.Webhook(message.Organization, message.Project, endpoint.Id, message.View);

        if (await StartAsync(key, message.From, cancellationToken) is not { } cursor)
        {
            return await SupersededAsync(message, cancellationToken);
        }

        var attempt = message.Attempt;

        // the webhook was enabled again or got a new URL after the page failed: the page's attempts start over, at once,
        // and a retry of the earlier schedule runs as a signal (that still reads the head)
        if (endpoint is not null && cursor.Attempt > 0 && cursor.RetryGeneration != endpoint.Generation)
        {
            cursor = cursor with { Attempt = 0, RetryAt = null, RetryGeneration = endpoint.Generation };
            attempt = 0;
        }

        if (attempt == 0)
        {
            if (cursor.Attempt > 0 && cursor.RetryAt > _timeProvider.GetUtcNow())
            {
                return ChangeEventDeliveryOutcome.RetryPending;
            }
        }
        else if (attempt != cursor.Attempt)
        {
            // The page's retries are over (delivered, passed or started over) while this one waited, maybe because its
            // queue message was sent again after a failure: it still hands on the head, as the signals that came
            // meanwhile were left to it.
            if (cursor.Attempt == 0)
            {
                await ContinueAsync(message, cursor.DeliveredThrough, cancellationToken);
            }

            return ChangeEventDeliveryOutcome.Stale;
        }

        if (cursor.DeliveredThrough >= message.Through)
        {
            if (message.Attempt > 0 || message.Recovered)
            {
                await ContinueAsync(message, cursor.DeliveredThrough, cancellationToken);
            }

            return ChangeEventDeliveryOutcome.UpToDate;
        }

        var limit = Webhooks.MaxEventsPerDelivery;
        var page = await _log.ReadRangeAsync(
            message.Organization,
            message.Project,
            message.View,
            cursor.DeliveredThrough,
            message.Through,
            limit,
            cancellationToken: cancellationToken);

        if (page.IsExpired)
        {
            return await ExpiredAsync(message, endpoint, cursor, page, cancellationToken);
        }

        // the signal saw more than this read: a replica behind the one that appended, not a failure. A page that ended at a
        // gap (events that expired before older ones, after EventRetentionHours was lowered) is no replica behind: its
        // events go now, and the next read, which starts at the gap, counts the gap as expired history.
        if (page.NextAvailableSequence is null && page.Events.Count < Math.Min(message.Through - cursor.DeliveredThrough, limit))
        {
            return await SendAgainAsync(message with { Behind = message.Behind + 1 }, ChangeEventDeliveryOutcome.Behind, cancellationToken);
        }

        var filter = endpoint?.GetTypeFilter();
        var events = filter is null ? page.Events : page.Events.Where(change => filter.Matches(change.Type)).ToList();

        if (events.Count == 0)
        {
            if (await _cursors.TrySaveAsync(cursor with { DeliveredThrough = page.LastSequence, Attempt = 0, RetryAt = null }, cancellationToken) is null)
            {
                return await SupersededAsync(message, cancellationToken);
            }

            await ContinueAsync(message, page.LastSequence, cancellationToken);
            return ChangeEventDeliveryOutcome.Skipped;
        }

        var now = _timeProvider.GetUtcNow();

        if (endpoint is { PausedUntil: { } pausedUntil } && pausedUntil > now)
        {
            var paused = new WebhookFailure
            {
                At = now,
                Message = $"Not sent: the receiver did not answer a delivery in time, so none connects before {pausedUntil:u}.",
            };
            return await FailedAsync(message, endpoint, cursor, page, paused, ChangeEventSendOutcome.TimedOut, attempted: false, cancellationToken);
        }

        var result = endpoint is null
            ? await _eventGrid!.SendAsync(PrepareForDelivery(events, includeActor: false), cancellationToken)
            : await SendToWebhookAsync(endpoint, message.View, events, cancellationToken);

        if (result.IsDelivered)
        {
            return await DeliveredAsync(message, endpoint, cursor, page, events.Count, cancellationToken);
        }

        var failure = new WebhookFailure { At = _timeProvider.GetUtcNow(), Status = result.Status, Message = result.Message };

        if (result.Outcome == ChangeEventSendOutcome.Gone && endpoint is not null)
        {
            return await GoneAsync(message, endpoint, cursor, failure, cancellationToken);
        }

        return await FailedAsync(message, endpoint, cursor, page, failure, result.Outcome, attempted: true, cancellationToken);
    }

    // The sink's cursor, stored before anything else is read or sent. The first signal that reaches the sink starts it at
    // the events it names (its From less one), not at the history; the first signals of a view arrive in any order (a
    // replica behind, a failed first post, a group replayed after it was parked), so a signal that names earlier events
    // lowers the start and the delivered position with it: those events are delivered, and some later ones again (at least
    // once). Null when other workers kept writing the cursor first.
    private async Task<ChangeEventCursor?> StartAsync(ChangeEventCursorKey key, long from, CancellationToken cancellationToken)
    {
        var start = Math.Max(0, from - 1);

        for (var attempt = 1; attempt <= MaxCursorStarts; attempt++)
        {
            var cursor = await _cursors.GetAsync(key, cancellationToken);

            if (cursor is not null && (from < 1 || start >= cursor.StartedAfter))
            {
                return cursor;
            }

            var started = cursor is null
                ? new ChangeEventCursor { Key = key, DeliveredThrough = start, StartedAfter = start }
                : cursor with { DeliveredThrough = Math.Min(cursor.DeliveredThrough, start), StartedAfter = start };

            if (await _cursors.TrySaveAsync(started, cancellationToken) is { } saved)
            {
                if (cursor is not null)
                {
                    _logger.LogInformation(
                        "The cursor of {Cursor} was lowered from {DeliveredThrough} to {Start} for events signalled after it started.",
                        key,
                        cursor.DeliveredThrough,
                        saved.DeliveredThrough);
                }

                return saved;
            }
        }

        return null;
    }

    private async Task<ChangeEventSendResult> SendToWebhookAsync(
        WebhookEndpoint endpoint,
        string view,
        IReadOnlyList<ChangeCloudEvent> events,
        CancellationToken cancellationToken)
    {
        var url = await _webhooks.GetUrlAsync(endpoint, cancellationToken);
        var keys = await _webhooks.GetSigningKeysAsync(endpoint, cancellationToken);

        try
        {
            var body = ChangeEventDeliveryJson.SerializeBatch(PrepareForDelivery(events, endpoint.IncludeActor));
            var messageId = WebhookSignatures.CreateMessageId(endpoint.Id, view, GetSequence(events[0]), GetSequence(events[^1]));
            var timestamp = _timeProvider.GetUtcNow().ToUnixTimeSeconds();

            return await _sender.SendAsync(
                new WebhookRequest
                {
                    Url = url,
                    Host = endpoint.UrlHost,
                    Fingerprint = endpoint.UrlFingerprint,
                    MessageId = messageId,
                    Timestamp = timestamp,
                    Signature = WebhookSignatures.CreateHeader(keys, messageId, timestamp, body),
                    Body = body,
                },
                cancellationToken);
        }
        finally
        {
            foreach (var key in keys)
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private async Task<ChangeEventDeliveryOutcome> DeliveredAsync(
        ChangeEventDeliveryMessage message,
        WebhookEndpoint? endpoint,
        ChangeEventCursor cursor,
        ChangeEventLogPage page,
        int count,
        CancellationToken cancellationToken)
    {
        if (await _cursors.TrySaveAsync(cursor with { DeliveredThrough = page.LastSequence, Attempt = 0, RetryAt = null }, cancellationToken) is null)
        {
            return await SupersededAsync(message, cancellationToken);
        }

        if (endpoint is not null)
        {
            await UpdateEndpointAsync(
                endpoint,
                current => current.FailedDeliveries > 0 || current.PausedUntil is not null ? current with { FailedDeliveries = 0, PausedUntil = null } : null,
                cancellationToken);
            _logger.LogDebug(
                "{Count} events of {Organization}/{Project}/{View} through {Sequence} delivered to webhook {WebhookId} at {Host} ({Fingerprint}).",
                count,
                message.Organization,
                message.Project,
                message.View,
                page.LastSequence,
                endpoint.Id,
                endpoint.UrlHost,
                endpoint.UrlFingerprint);
        }
        else
        {
            _logger.LogDebug(
                "{Count} events of {Organization}/{Project}/{View} through {Sequence} sent to Event Grid.",
                count,
                message.Organization,
                message.Project,
                message.View,
                page.LastSequence);
        }

        await ContinueAsync(message, page.LastSequence, cancellationToken);
        return ChangeEventDeliveryOutcome.Delivered;
    }

    private async Task<ChangeEventDeliveryOutcome> GoneAsync(
        ChangeEventDeliveryMessage message,
        WebhookEndpoint endpoint,
        ChangeEventCursor cursor,
        WebhookFailure failure,
        CancellationToken cancellationToken)
    {
        // the page stays: a webhook enabled again starts with it, without a retry it would wait for
        if ((cursor.Attempt != 0 || cursor.RetryAt is not null)
            && await _cursors.TrySaveAsync(cursor with { Attempt = 0, RetryAt = null }, cancellationToken) is null)
        {
            return await SupersededAsync(message, cancellationToken);
        }

        const string reason = "The receiver answered 410 Gone.";
        await UpdateEndpointAsync(endpoint, current => current with { Enabled = false, DisabledReason = reason, LastFailure = failure }, cancellationToken);
        _logger.LogWarning(
            "Webhook {WebhookId} of {Organization}/{Project} at {Host} ({Fingerprint}) is disabled: {Reason}",
            endpoint.Id,
            message.Organization,
            message.Project,
            endpoint.UrlHost,
            endpoint.UrlFingerprint,
            reason);
        return ChangeEventDeliveryOutcome.Disabled;
    }

    // A failed attempt: a retry on the schedule, or after the last one a failed delivery. attempted is false for a page
    // that was not sent because its webhook is paused; it keeps the webhook's last failure and pause as they are.
    private async Task<ChangeEventDeliveryOutcome> FailedAsync(
        ChangeEventDeliveryMessage message,
        WebhookEndpoint? endpoint,
        ChangeEventCursor cursor,
        ChangeEventLogPage page,
        WebhookFailure failure,
        ChangeEventSendOutcome outcome,
        bool attempted,
        CancellationToken cancellationToken)
    {
        var attempt = cursor.Attempt + 1;
        var pause = attempted && outcome == ChangeEventSendOutcome.TimedOut;
        var level = attempted ? LogLevel.Warning : LogLevel.Information;

        if (attempt < Webhooks.MaxAttempts)
        {
            var delay = ChangeEventDeliveryMessage.GetRetryDelay(attempt);

            // The retry first: a failure between the two leaves a retry that ends stale, never a cursor that waits for a
            // retry nobody sent. Of two workers that failed the same page, the one whose cursor write lost sends its
            // message again as a signal, and its retry ends stale or delivers the page once more.
            await _queue.SendAsync(message with { Attempt = attempt, Behind = 0, Recovered = false }, delay, cancellationToken);

            var retry = cursor with { Attempt = attempt, RetryAt = failure.At + delay, RetryGeneration = endpoint?.Generation ?? 0 };

            if (await _cursors.TrySaveAsync(retry, cancellationToken) is null)
            {
                return await SupersededAsync(message, cancellationToken);
            }

            if (endpoint is not null && attempted)
            {
                await UpdateEndpointAsync(
                    endpoint,
                    current => current with { LastFailure = failure, PausedUntil = pause ? failure.At + PauseAfterTimeout : current.PausedUntil },
                    cancellationToken);
            }

            _logger.Log(
                level,
                "Attempt {Attempt} of {MaxAttempts} to deliver the events of {Organization}/{Project}/{View} through {Sequence} to {Sink} failed ({Status}: {Failure}); the next in {Delay}.",
                attempt,
                Webhooks.MaxAttempts,
                message.Organization,
                message.Project,
                message.View,
                page.LastSequence,
                Describe(endpoint),
                failure.Status,
                failure.Message,
                delay);
            return ChangeEventDeliveryOutcome.RetryScheduled;
        }

        // the last attempt: the page counts as a failed delivery and the cursor moves past it
        if (await _cursors.TrySaveAsync(cursor with { DeliveredThrough = page.LastSequence, Attempt = 0, RetryAt = null }, cancellationToken) is null)
        {
            return await SupersededAsync(message, cancellationToken);
        }

        if (endpoint is null)
        {
            _logger.LogError(
                "The events {First} to {Last} of {Organization}/{Project}/{View} could not be sent to Event Grid in {MaxAttempts} attempts and were skipped ({Status}: {Failure}).",
                GetSequence(page.Events[0]),
                page.LastSequence,
                message.Organization,
                message.Project,
                message.View,
                Webhooks.MaxAttempts,
                failure.Status,
                failure.Message);
        }
        else if (!await RecordFailedDeliveryAsync(message, endpoint, failure, attempted, pause, cancellationToken))
        {
            return ChangeEventDeliveryOutcome.Failed;
        }

        await ContinueAsync(message, page.LastSequence, cancellationToken);
        return ChangeEventDeliveryOutcome.Failed;
    }

    private async Task<ChangeEventDeliveryOutcome> ExpiredAsync(
        ChangeEventDeliveryMessage message,
        WebhookEndpoint? endpoint,
        ChangeEventCursor cursor,
        ChangeEventLogPage page,
        CancellationToken cancellationToken)
    {
        var oldest = Math.Max(page.OldestAvailableSequence ?? cursor.DeliveredThrough + 1, cursor.DeliveredThrough + 1);
        var deliveredThrough = oldest - 1;

        if (await _cursors.TrySaveAsync(cursor with { DeliveredThrough = deliveredThrough, Attempt = 0, RetryAt = null }, cancellationToken) is null)
        {
            return await SupersededAsync(message, cancellationToken);
        }

        var failure = new WebhookFailure
        {
            At = _timeProvider.GetUtcNow(),
            Message = $"The events {cursor.DeliveredThrough + 1} to {deliveredThrough} of the view {message.View} expired before they were delivered.",
        };

        if (endpoint is null)
        {
            _logger.LogError(
                "The events {First} to {Last} of {Organization}/{Project}/{View} expired before they were sent to Event Grid.",
                cursor.DeliveredThrough + 1,
                deliveredThrough,
                message.Organization,
                message.Project,
                message.View);
        }
        else if (!await RecordFailedDeliveryAsync(message, endpoint, failure, attempted: true, pause: false, cancellationToken))
        {
            return ChangeEventDeliveryOutcome.Expired;
        }

        await ContinueAsync(message, deliveredThrough, cancellationToken);
        return ChangeEventDeliveryOutcome.Expired;
    }

    // One more failed delivery of the webhook; false when the webhook is disabled (or gone) after it. A page that was not
    // sent (attempted false) keeps the webhook's last failure, which says why it is paused.
    private async Task<bool> RecordFailedDeliveryAsync(
        ChangeEventDeliveryMessage message,
        WebhookEndpoint endpoint,
        WebhookFailure failure,
        bool attempted,
        bool pause,
        CancellationToken cancellationToken)
    {
        var limit = Webhooks.DisableAfterFailedDeliveries;
        var stored = await UpdateEndpointAsync(
            endpoint,
            current =>
            {
                var failed = current.FailedDeliveries + 1;
                var disable = current.Enabled && failed >= limit;

                return current with
                {
                    FailedDeliveries = failed,
                    LastFailure = attempted ? failure : current.LastFailure,
                    PausedUntil = pause ? failure.At + PauseAfterTimeout : current.PausedUntil,
                    Enabled = current.Enabled && !disable,
                    DisabledReason = disable ? $"{failed} deliveries in a row failed." : current.DisabledReason,
                };
            },
            cancellationToken);

        _logger.LogWarning(
            "A delivery of {Organization}/{Project}/{View} to webhook {WebhookId} at {Host} ({Fingerprint}) failed ({Status}: {Failure}); {Failed} in a row, enabled {Enabled}.",
            message.Organization,
            message.Project,
            message.View,
            endpoint.Id,
            endpoint.UrlHost,
            endpoint.UrlFingerprint,
            failure.Status,
            failure.Message,
            stored?.FailedDeliveries,
            stored?.Enabled ?? false);
        return stored?.Enabled ?? false;
    }

    // After the cursor moved to deliveredThrough: the next page at once while events wait. A retry or a recovered message
    // names an old head, and the signals that came while it waited were dropped, so it reads the head to know.
    private async Task ContinueAsync(ChangeEventDeliveryMessage message, long deliveredThrough, CancellationToken cancellationToken)
    {
        var through = message.Through;

        if (message.Attempt > 0 || message.Recovered)
        {
            var head = await _log.GetHeadAsync(message.Organization, message.Project, message.View, cancellationToken: cancellationToken);
            through = Math.Max(through, head.LastSequence);
        }

        if (deliveredThrough < through)
        {
            await _queue.SendAsync(
                message with { From = deliveredThrough + 1, Through = through, Attempt = 0, Behind = 0, Recovered = false },
                TimeSpan.Zero,
                cancellationToken);
        }
    }

    // Another worker wrote the cursor first: this message comes back as a signal, so its head is checked against the cursor
    // that worker left (a retry it had is that worker's now).
    private Task<ChangeEventDeliveryOutcome> SupersededAsync(ChangeEventDeliveryMessage message, CancellationToken cancellationToken)
    {
        return SendAgainAsync(message with { Attempt = 0, Behind = message.Behind + 1 }, ChangeEventDeliveryOutcome.Superseded, cancellationToken);
    }

    // The message again after a short delay: the replica catches up (the same message), or the cursor another worker
    // wrote is read again (as a signal), so the head it names is still delivered. At most MaxBehind times; a later signal
    // resumes from the cursor.
    private async Task<ChangeEventDeliveryOutcome> SendAgainAsync(ChangeEventDeliveryMessage next, ChangeEventDeliveryOutcome outcome, CancellationToken cancellationToken)
    {
        if (next.Behind > ChangeEventDeliveryMessage.MaxBehind)
        {
            _logger.LogWarning(
                "The delivery {Message} gave up after {Count} re-sends ({Outcome}); a later signal resumes from the cursor.",
                next,
                ChangeEventDeliveryMessage.MaxBehind,
                outcome);
            return ChangeEventDeliveryOutcome.BehindGaveUp;
        }

        await _queue.SendAsync(next, ChangeEventDeliveryMessage.BehindDelay, cancellationToken);
        return outcome;
    }

    // Applies a change of the delivery state to the webhook, read again when another write came first; null when the
    // webhook is gone. A change that returns null leaves the webhook as it is.
    private async Task<WebhookEndpoint?> UpdateEndpointAsync(
        WebhookEndpoint endpoint,
        Func<WebhookEndpoint, WebhookEndpoint?> change,
        CancellationToken cancellationToken)
    {
        WebhookEndpoint? current = endpoint;

        for (var attempt = 1; attempt <= MaxEndpointWrites; attempt++)
        {
            var next = change(current);

            if (next is null)
            {
                return current;
            }

            if (await _endpoints.TryReplaceAsync(next, cancellationToken) is { } stored)
            {
                return stored;
            }

            current = await _endpoints.GetAsync(endpoint.Organization, endpoint.Project, endpoint.Id, cancellationToken);

            if (current is null)
            {
                return null;
            }
        }

        _logger.LogWarning(
            "The delivery state of webhook {WebhookId} of {Organization}/{Project} was changed concurrently {Count} times and is not written.",
            endpoint.Id,
            endpoint.Organization,
            endpoint.Project,
            MaxEndpointWrites);
        return current;
    }
}
