namespace _42.Platform.Storyteller.ChangeEvents;

// One read of a watch: the events the caller sees, in their order, and where the next read starts.
public sealed record class ChangeEventWatchResult
{
    public required IReadOnlyList<ChangeCloudEvent> Events { get; init; }

    // The sequence of the last event the read considered, also one the filters left out, so those never come again;
    // the sequence it started after when it found none (also for a position the log does not show yet).
    public required long LastSequence { get; init; }

    // The read stopped with more events of the log after LastSequence: the next read can follow at once.
    public bool HasMore { get; init; }

    public string? ConsistencyToken { get; init; }
}
