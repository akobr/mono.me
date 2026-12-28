namespace _42.Platform.Storyteller.Accessing;

// The current request is a write of a client app that may only read, and passed because the person's write consent allows
// it (ActorRestrictionMiddleware of the API). Ambient, as KeyValueCallerContext: the services and the secret rights hold
// the limits of a consent (WriteConsentLimits) without a parameter somebody could forget to pass.
public static class WriteConsentScope
{
    private static readonly AsyncLocal<bool> Ambient = new();

    public static bool IsActive => Ambient.Value;

    // Active for what the caller awaits until the result is disposed. An async method sees it only when it enters the
    // scope itself: a value set in a method it awaits doesn't come back.
    public static IDisposable Enter()
    {
        var previous = Ambient.Value;
        Ambient.Value = true;
        return new Scope(previous);
    }

    private sealed class Scope(bool previous) : IDisposable
    {
        public void Dispose()
        {
            Ambient.Value = previous;
        }
    }
}
