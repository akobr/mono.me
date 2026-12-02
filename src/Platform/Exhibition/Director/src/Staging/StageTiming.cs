namespace _42.Platform.Exhibition.Director.Staging;

// The clockwork of the stage. Every wait runs on the TimeProvider of the service.
internal static class StageTiming
{
    // How many finished runs the stage remembers.
    public const int RecentRuns = 5;

    // A write that got no lasting answer is sent again twice at once, after these waits.
    public static readonly IReadOnlyList<TimeSpan> RetryBackoff = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    // After that a restore is sent again at this pace, for as long as the stage stays busy.
    public static readonly TimeSpan RestoreRetryInterval = TimeSpan.FromSeconds(15);

    // One attempt of a write. The API answers a patch in well under a second; a cold start of it takes longer.
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(30);

    // At a new revision the old process runs until the new one is ready, and may still write. So the new process
    // restores the catalog once more, this long after its start.
    public static readonly TimeSpan RepeatAfterStart = TimeSpan.FromSeconds(90);

    // The applications read at their fast pace until this long after a run or a preparation of the stage ended, so
    // they see what it put back soon.
    public static readonly TimeSpan LiveAfterWork = TimeSpan.FromSeconds(60);

    // What the host gives the Director to put a run back when the service stops.
    public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(30);
}
