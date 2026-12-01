namespace _42.Platform.Exhibition.Apps.Shared;

// Exhibition:Refresh: the two speeds of reading the platform, and how long a request waits for a read. The intervals
// are what bounds the load on the platform, whatever the number of visitors: a read starts no sooner than nine tenths
// of its interval after the one before it started (ReadPace), so a client that polls at the pace of the interval gets
// a read with every poll, and the fastest client one read in 0.9 intervals. A value is a TimeSpan, as 00:00:03.
public sealed class ExhibitionRefreshOptions
{
    public const string SectionName = "Exhibition:Refresh";

    // While the stage is live: a run is on stage or the Director puts its catalog back, and a minute after either.
    public RefreshIntervals Live { get; set; } = new() { Configuration = TimeSpan.FromSeconds(3), Tenants = TimeSpan.FromSeconds(5) };

    // Otherwise.
    public RefreshIntervals Idle { get; set; } = new() { Configuration = TimeSpan.FromSeconds(30), Tenants = TimeSpan.FromSeconds(60) };

    // For a developer without a Director: the stage is always live.
    public bool AlwaysLive { get; set; }

    // How long a request waits for a read in flight when an earlier answer of the platform is at hand, counted from
    // the start of that read. After it the request answers from the earlier snapshot or list as it is, and the read
    // goes on for the requests after it. Without an earlier answer a request waits for the end of the read.
    public TimeSpan WaitBudget { get; set; } = TimeSpan.FromSeconds(2);

    public RefreshIntervals At(bool live)
    {
        return live ? Live : Idle;
    }
}
