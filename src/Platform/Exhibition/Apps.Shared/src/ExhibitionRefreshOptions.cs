namespace _42.Platform.Exhibition.Apps.Shared;

// Exhibition:Refresh: the two speeds of reading the platform. The intervals are what bounds the load on the platform,
// whatever the number of visitors. A value is a TimeSpan, as 00:00:03.
public sealed class ExhibitionRefreshOptions
{
    public const string SectionName = "Exhibition:Refresh";

    // While a run is on stage.
    public RefreshIntervals Live { get; set; } = new() { Configuration = TimeSpan.FromSeconds(3), Tenants = TimeSpan.FromSeconds(5) };

    // Otherwise.
    public RefreshIntervals Idle { get; set; } = new() { Configuration = TimeSpan.FromSeconds(30), Tenants = TimeSpan.FromSeconds(60) };

    // For a developer without a Director: the stage is always live.
    public bool AlwaysLive { get; set; }

    public RefreshIntervals At(bool live)
    {
        return live ? Live : Idle;
    }
}
