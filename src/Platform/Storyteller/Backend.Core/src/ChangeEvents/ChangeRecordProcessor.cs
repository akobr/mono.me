using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Platform.Storyteller.ChangeEvents;

// Turns change records into the events of their views' logs (spec 424-49, section 6). The records are grouped by
// organization, project and view, keeping their order; each group is appended (IChangeEventLog maps the records to
// their events) and signalled on its own, with MaxTries tries in process, so a failing view does not hold back the
// others. Appending is idempotent: a group processed again keeps its numbers and only signals again. A record that can
// never be appended (no view, no changes, an entry without its key or operation) is logged and left out, so it does not
// fail the records of its view with it.
public sealed class ChangeRecordProcessor
{
    public const int MaxTries = 3;

    private readonly IChangeEventLog _log;
    private readonly IChangeRecordParking _parking;
    private readonly IChangeEventSignals _signals;
    private readonly ILogger<ChangeRecordProcessor> _logger;
    private readonly TimeProvider _timeProvider;

    public ChangeRecordProcessor(
        IChangeEventLog log,
        IChangeRecordParking parking,
        IChangeEventSignals? signals = null,
        ILogger<ChangeRecordProcessor>? logger = null,
        TimeProvider? timeProvider = null)
    {
        _log = log;
        _parking = parking;
        _signals = signals ?? NoChangeEventSignals.Instance;
        _logger = logger ?? NullLogger<ChangeRecordProcessor>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // The pause before the second try of a failing group, twice as long before the third; the tests run without it.
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    // The trigger: a group that still fails after its tries is parked (IChangeRecordParking) for a replay after the first
    // of ChangeRecordParkedMessage.ReplayDelays, and the others count as done. Throws only when parking fails, so the
    // whole batch is read again.
    public Task<ChangeRecordProcessingResult> ProcessAsync(IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
    {
        return RunAsync(records, park: true, cancellationToken);
    }

    // The replay of parked records (ChangeRecordReplayer): a group that still fails after its tries is returned as
    // Failed, neither parked nor thrown; the replayer decides when it is tried again.
    public Task<ChangeRecordProcessingResult> ReplayAsync(IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
    {
        return RunAsync(records, park: false, cancellationToken);
    }

    // The groups in the order of their first records, each with its records in their order.
    public static IReadOnlyList<ChangeRecordGroup> Group(IEnumerable<ChangeRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var groups = new List<(string Organization, string Project, string View, List<ChangeRecord> Records)>();
        var indexes = new Dictionary<(string Organization, string Project, string View), int>();

        foreach (var record in records)
        {
            var key = (record.Organization, record.Project, record.View);

            if (!indexes.TryGetValue(key, out var index))
            {
                index = groups.Count;
                indexes.Add(key, index);
                groups.Add((record.Organization, record.Project, record.View, []));
            }

            groups[index].Records.Add(record);
        }

        return groups
            .Select(group => new ChangeRecordGroup(group.Organization, group.Project, group.View, group.Records))
            .ToList();
    }

    // Everything the mapper needs: a record read from JSON may hold nulls where its type has none.
    private static bool IsComplete(ChangeRecord? record)
    {
        return record is not null
               && !string.IsNullOrWhiteSpace(record.Id)
               && !string.IsNullOrWhiteSpace(record.Organization)
               && !string.IsNullOrWhiteSpace(record.Project)
               && !string.IsNullOrWhiteSpace(record.View)
               && record.Changes is not null
               && record.Changes.All(IsComplete);
    }

    private static bool IsComplete(ChangeEntry? entry)
    {
        return entry is not null
               && Enum.IsDefined(entry.Kind)
               && !string.IsNullOrWhiteSpace(entry.Key)
               && !string.IsNullOrWhiteSpace(entry.Operation);
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken)
    {
        return exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
    }

    private async Task<ChangeRecordProcessingResult> RunAsync(IReadOnlyList<ChangeRecord> records, bool park, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);

        // a record that misses its view, or holds an entry the mapper cannot map, can never be appended: retrying or
        // parking it would only fail again, and the other records of its view with it
        var incomplete = records.Where(record => !IsComplete(record)).ToList();

        foreach (var record in incomplete)
        {
            _logger.LogError(
                "A change record without its organization, project, view or complete changes was skipped; its events are lost: {RecordId} of {Organization}/{PartitionKey}.",
                record?.Id,
                record?.Organization,
                record?.PartitionKey);
        }

        var groups = Group(incomplete.Count == 0 ? records : records.Where(IsComplete));

        if (groups.Count == 0)
        {
            return ChangeRecordProcessingResult.Empty;
        }

        var appended = new List<ChangeEventAppendedGroup>(groups.Count);
        var failed = new List<(ChangeRecordGroup Group, Exception Error)>();

        foreach (var group in groups)
        {
            var (result, error) = await TryProcessGroupAsync(group, cancellationToken);

            if (result is not null)
            {
                appended.Add(result);
            }
            else
            {
                failed.Add((group, error!));
            }
        }

        if (failed.Count == 0)
        {
            return new ChangeRecordProcessingResult { Appended = appended, Parked = [] };
        }

        if (!park)
        {
            foreach (var (group, error) in failed)
            {
                _logger.LogWarning(error, "The replay of the change records of {Group} failed {MaxTries} times.", group, MaxTries);
            }

            return new ChangeRecordProcessingResult { Appended = appended, Parked = [], Failed = failed.Select(pair => pair.Group).ToList() };
        }

        await ParkAsync(failed, cancellationToken);
        return new ChangeRecordProcessingResult { Appended = appended, Parked = failed.Select(pair => pair.Group).ToList() };
    }

    private async Task<(ChangeEventAppendedGroup? Result, Exception? Error)> TryProcessGroupAsync(ChangeRecordGroup group, CancellationToken cancellationToken)
    {
        Exception? lastError = null;

        for (var attempt = 1; attempt <= MaxTries; attempt++)
        {
            try
            {
                var append = await _log.AppendAsync(group.Organization, group.Project, group.View, group.Records, cancellationToken);
                var appended = new ChangeEventAppendedGroup(group.Organization, group.Project, group.View, group.Records, append);

                await _signals.SignalAsync(appended, cancellationToken);
                return (appended, null);
            }
            catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
            {
                lastError = exception;
                _logger.LogWarning(
                    exception,
                    "Try {Attempt} of {MaxTries} of the {Count} change records of {Group} failed.",
                    attempt,
                    MaxTries,
                    group.Records.Count,
                    group);

                if (attempt < MaxTries && RetryDelay > TimeSpan.Zero)
                {
                    await Task.Delay(RetryDelay * attempt, cancellationToken);
                }
            }
        }

        return (null, lastError);
    }

    // The references of each failed group, per partition of its records (a view's records come from several). Every
    // group is tried before a failure to park throws.
    private async Task ParkAsync(IReadOnlyList<(ChangeRecordGroup Group, Exception Error)> failed, CancellationToken cancellationToken)
    {
        var errors = new List<Exception>();
        var parkedAt = _timeProvider.GetUtcNow();
        var delay = ChangeRecordParkedMessage.GetReplayDelay(0);

        foreach (var (group, error) in failed)
        {
            _logger.LogError(
                error,
                "The change records of {Group} failed {MaxTries} times and are parked for a replay: {RecordIds}.",
                group,
                MaxTries,
                string.Join(", ", group.Records.Select(record => record.Id)));

            foreach (var partition in group.Records.GroupBy(record => record.PartitionKey, StringComparer.Ordinal))
            {
                var ids = partition.Select(record => record.Id).ToList();

                if (string.IsNullOrWhiteSpace(partition.Key))
                {
                    // nothing can read them back without their partition: parking them would fail every retry
                    _logger.LogError(
                        "The change records {RecordIds} of {Group} have no partition key and cannot be parked; their events are lost.",
                        string.Join(", ", ids),
                        group);
                    continue;
                }

                try
                {
                    foreach (var message in ChangeRecordParkedMessage.Create(group.Organization, partition.Key, ids, parkedAt))
                    {
                        await _parking.ParkAsync(message, delay, cancellationToken);
                    }
                }
                catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
                {
                    errors.Add(exception);
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new ChangeEventProcessingException(
                $"The change records of {failed.Count} failing view(s) could not be parked: {string.Join(", ", failed.Select(pair => pair.Group))}.",
                errors.Count == 1 ? errors[0] : new AggregateException(errors));
        }
    }
}
