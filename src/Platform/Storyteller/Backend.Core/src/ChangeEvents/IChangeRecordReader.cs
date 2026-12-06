namespace _42.Platform.Storyteller.ChangeEvents;

// Reads change records back by their references, for the replay of a parked group: they live in the partition of their
// change for ChangeEventsOptions.RecordRetentionHours.
public interface IChangeRecordReader
{
    // The records of the ids in the order of the ids; an id without a record (expired, not a change record, or one that
    // cannot be read) is reported in MissingIds instead.
    Task<ChangeRecordReadResult> ReadAsync(
        string organization,
        string partitionKey,
        IReadOnlyList<string> recordIds,
        CancellationToken cancellationToken = default);
}
