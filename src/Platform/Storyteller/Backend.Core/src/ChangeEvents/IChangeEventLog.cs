namespace _42.Platform.Storyteller.ChangeEvents;

// The log of a view's change events: one segment per change record, numbered without gaps from 1. The watch and the
// deliveries read it after a sequence they know; the segments expire after ChangeEventsOptions.EventRetentionHours.
public interface IChangeEventLog
{
    // Appends the events of the records (ChangeEventMapper), in the records' order, after the head. A record appended
    // before (a retry, a record read twice from the change feed) keeps its numbers. Every record must be of the view;
    // a record without events gets no numbers and no range.
    Task<ChangeEventAppendResult> AppendAsync(
        string organization,
        string project,
        string view,
        IReadOnlyList<ChangeRecord> records,
        CancellationToken cancellationToken = default);

    // The last sequence of the log (0 for a log without events) and the consistency token of the read, which a later
    // read passes to see at least what this one saw.
    Task<ChangeEventHead> GetHeadAsync(
        string organization,
        string project,
        string view,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default);

    // At most limit events after the sequence after, in their order. Expired when the event after+1 is gone.
    Task<ChangeEventLogPage> ReadAsync(
        string organization,
        string project,
        string view,
        long after,
        int limit,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default);

    // At most limit events with a sequence above after and up to through (a delivery reads up to the head its signal
    // saw). Expired as for ReadAsync.
    Task<ChangeEventLogPage> ReadRangeAsync(
        string organization,
        string project,
        string view,
        long after,
        long through,
        int limit,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default);
}
