namespace _42.Platform.Exhibition.Apps.Shared;

// The pace of the reads of the platform, the same for the directory and for every configuration: when the next read
// is due, and how long a request waits for a read in flight.
internal static class ReadPace
{
    // A read is due once this share of its interval has passed since the last read started. Why not the whole
    // interval: a client that polls at the pace of the interval is never exactly on time. Its timer, the network and
    // the request itself move every poll by some milliseconds, and a poll that comes a moment early would find the
    // read not due yet, so the application would read at every second poll. A tenth of the interval is the room for
    // that jitter.
    public const double DueShare = 0.9;

    // startedAt: when the latest read started, however it ended; null before the first one. The interval counts from
    // the start of a read, not from its end: counted from the end, the time that a read takes would push the next one
    // just past the next poll.
    public static bool IsDue(DateTimeOffset? startedAt, TimeSpan interval, DateTimeOffset now)
    {
        return startedAt is not { } started || now - started >= interval * DueShare;
    }

    // Waits for a read in flight. until: the moment at which the caller stops waiting and answers from what it has,
    // the start of the read plus the wait budget; null waits for the end of the read, as a caller without an earlier
    // answer must. So the request that starts a read waits the whole budget, and a request that finds the read older
    // than that does not wait at all. The read belongs to every caller and goes on when this one stops waiting: a
    // caller's token and its budget end its own wait only.
    public static async Task WaitAsync(Task reading, DateTimeOffset? until, TimeProvider time, CancellationToken cancellationToken)
    {
        if (until is not { } deadline)
        {
            await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        // What is left is counted here, at the wait itself: whoever moves the clock before it is not waited for twice.
        var left = deadline - time.GetUtcNow();

        if (left <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            await reading.WaitAsync(left, time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The caller answers from what it has. The read serves the requests after this one.
        }
    }
}
