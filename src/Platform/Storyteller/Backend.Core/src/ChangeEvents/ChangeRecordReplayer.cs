using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The replay of parked change records (spec 424-49, section 4): reads them back by their ids and processes them. The
// trigger parks a group after an outage of about a second, and the queue's own retries come at once, so a replay that
// fails is not thrown: the records that failed are parked again, later each time (ChangeRecordParkedMessage.ReplayDelays),
// for as long as any of them still exists. Records that expired meanwhile are logged as lost and the rest goes on. Only a
// failure to park them again, or records that would all expire before the next try, throw: the queue then retries the
// message and moves it to its poison queue, whose function logs the ids.
public sealed class ChangeRecordReplayer
{
    private readonly IChangeRecordReader _reader;
    private readonly ChangeRecordProcessor _processor;
    private readonly IChangeRecordParking _parking;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChangeRecordReplayer> _logger;

    public ChangeRecordReplayer(
        IChangeRecordReader reader,
        ChangeRecordProcessor processor,
        IChangeRecordParking parking,
        IOptions<ChangeEventsOptions> options,
        TimeProvider? timeProvider = null,
        ILogger<ChangeRecordReplayer>? logger = null)
    {
        _reader = reader;
        _processor = processor;
        _parking = parking;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ChangeRecordReplayer>.Instance;
    }

    public async Task<ChangeRecordReplayResult> ReplayAsync(ChangeRecordParkedMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        ChangeRecordReadResult read;

        try
        {
            read = await _reader.ReadAsync(message.Organization, message.PartitionKey, message.RecordIds, cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            // nothing was read: every record is tried again, and the time it was first parked bounds their life
            return await ParkAgainAsync(message, message.RecordIds, youngest: null, exception, cancellationToken);
        }

        if (read.MissingIds.Count > 0)
        {
            _logger.LogError(
                "{Count} parked change records of {Organization}/{PartitionKey} are gone (expired) or cannot be read, and their events are lost: {RecordIds}.",
                read.MissingIds.Count,
                message.Organization,
                message.PartitionKey,
                string.Join(", ", read.MissingIds));
        }

        if (read.Records.Count == 0)
        {
            return new ChangeRecordReplayResult { Replayed = 0, MissingIds = read.MissingIds };
        }

        var result = await _processor.ReplayAsync(read.Records, cancellationToken);

        if (result.Failed.Count == 0)
        {
            return new ChangeRecordReplayResult { Replayed = read.Records.Count, MissingIds = read.MissingIds };
        }

        // only the records of the failed views, in the order of the message
        var failed = result.Failed.SelectMany(group => group.Records).ToList();
        var failedIds = failed.Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        var ids = message.RecordIds.Where(failedIds.Contains).ToList();
        var parked = await ParkAgainAsync(message, ids, failed.Max(record => record.Time), error: null, cancellationToken);
        return parked with { Replayed = read.Records.Count - failed.Count, MissingIds = read.MissingIds };
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken)
    {
        return exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
    }

    // Parks the ids again for the next attempt, unless every record is gone by then: each record expires
    // RecordRetentionHours after it was written, and none was written after the youngest one read (or, without a read,
    // after the trigger first parked them).
    private async Task<ChangeRecordReplayResult> ParkAgainAsync(
        ChangeRecordParkedMessage message,
        IReadOnlyList<string> ids,
        DateTimeOffset? youngest,
        Exception? error,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var parkedAt = message.ParkedAt ?? now;
        var attempt = message.Attempt + 1;
        var delay = ChangeRecordParkedMessage.GetReplayDelay(attempt);
        var expiresAt = (youngest ?? parkedAt) + _options.Value.RecordRetention;

        if (now + delay >= expiresAt)
        {
            throw new ChangeEventProcessingException(
                $"The replay of {ids.Count} parked change records of {message.Organization}/{message.PartitionKey} failed {attempt} times, and they expire before the next try: {string.Join(", ", ids)}.",
                error);
        }

        var again = message with { RecordIds = ids, Attempt = attempt, ParkedAt = parkedAt };
        await _parking.ParkAsync(again, delay, cancellationToken);

        _logger.LogWarning(
            error,
            "The replay {Attempt} of {Count} parked change records of {Organization}/{PartitionKey} failed; they are parked again for a replay in {Delay}: {RecordIds}.",
            attempt,
            ids.Count,
            message.Organization,
            message.PartitionKey,
            delay,
            string.Join(", ", ids));

        return new ChangeRecordReplayResult { Replayed = 0, MissingIds = [], ParkedAgain = again, Delay = delay };
    }
}
