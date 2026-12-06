namespace _42.Platform.Storyteller.ChangeEvents;

// How far the deliveries of a view's events to one sink got (spec 424-49, section 8.4): the last sequence delivered, where
// the cursor started, and the attempt of a page that failed with when it is tried again.
public sealed record class ChangeEventCursor
{
    public required ChangeEventCursorKey Key { get; init; }

    // The last sequence of the view's log that was delivered or passed over; 0 before the first delivery.
    public long DeliveredThrough { get; init; }

    // The sequence the deliveries of this cursor started after: the events at or below it never went through it. The first
    // signal that reaches a sink sets it (its first event less one), and a signal that names earlier events lowers it and
    // DeliveredThrough with it, so the order in which the first signals arrive loses nothing.
    public long StartedAfter { get; init; }

    // The attempts of the page after DeliveredThrough that failed; 0 while none failed.
    public int Attempt { get; init; }

    // When the page is tried again; null while no retry is scheduled.
    public DateTimeOffset? RetryAt { get; init; }

    // The webhook's Generation when the page's attempts failed: a webhook enabled again or given a new URL since then
    // starts the page's attempts over, at once (always 0 for Event Grid).
    public ulong RetryGeneration { get; init; }

    // The ETag of the read; null for a cursor not stored yet.
    public string? ETag { get; init; }
}
