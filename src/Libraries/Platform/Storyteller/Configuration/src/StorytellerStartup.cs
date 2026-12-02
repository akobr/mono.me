namespace _42.Platform.Storyteller.Sdk.Configuring;

// When a Storyteller source reads the platform for the first time.
public enum StorytellerStartup
{
    // The first Load() reads the platform, synchronously and within ReadTimeout.
    Blocking = 0,

    // The first Load() does not wait for the platform: it starts from the cache entry, or empty. The first read runs when
    // the host has started (AddStorytellerConfiguration()), or when the application calls TryRefreshAsync, and its
    // document is applied like a refresh; the polls start after it. No answer of the platform fails the start.
    Deferred,
}
