namespace _42.Platform.Storyteller.ChangeEvents;

// One read of a view's log.
public sealed record class ChangeEventLogPage
{
    // The events after the sequence the read started from, in their order, each with its sequence.
    public required IReadOnlyList<ChangeCloudEvent> Events { get; init; }

    // The sequence of the last event of the page, or the one the read started from when it has none: where the next
    // read starts.
    public required long LastSequence { get; init; }

    // The events right after the start are gone (their retention ended): the reader cannot go on from there. Such a
    // page has no events.
    public bool IsExpired { get; init; }

    // Of an expired page: the first sequence the log still holds after the start, or the head + 1 when it holds none.
    public long? OldestAvailableSequence { get; init; }

    // The head, when the read looked at it (a read that found no events looks at it to tell nothing new from expired).
    public long? Head { get; init; }

    // The page took as many events as it could: more may follow its last one.
    public bool IsFull { get; init; }

    // The consistency token of the read, for the next read of the same reader.
    public string? ConsistencyToken { get; init; }
}
