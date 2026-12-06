namespace _42.Platform.Storyteller.ChangeEvents;

// Keeps the references of records whose group kept failing, so they are processed again later (the queue
// ChangeEventNames.ParkedQueue). Only references: the records stay in their partition until their ttl.
public interface IChangeRecordParking
{
    // The message is replayed after delay (zero: at once). Throws when it could not be kept; the caller then fails its
    // own invocation, so the batch or the message is read again.
    Task ParkAsync(
        ChangeRecordParkedMessage message,
        TimeSpan delay,
        CancellationToken cancellationToken = default);
}
