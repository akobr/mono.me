namespace _42.Platform.Exhibition.Apps.Shared;

// What the application knows of one configuration now: the last good snapshot, and how the latest read failed. Both
// together are a stale snapshot; neither is a key that was never asked for.
internal sealed record ConfigurationRead(ConfigurationSnapshot? Snapshot, PlatformFailure? Failure)
{
    public static ConfigurationRead None { get; } = new(null, PlatformFailure.Unavailable);

    public bool IsStale => Snapshot is not null && Failure is not null;
}
