namespace _42.Testing.UI.Automation.Runtime;

// The set-up of a fixture that several tests share failed (AutomationSession.SetUpSharedAsync). Every test that reads the
// fixture fails with it, and it never runs again: the engine sets a shared fixture up once per run. Its message is
// redacted, and it keeps the set-up's exception as its inner exception only when that exception's text holds no secret.
public sealed class SharedFixtureException : Exception
{
    public SharedFixtureException(string message, bool isBlocking, Exception? innerException)
        : base(message, innerException)
    {
        IsBlocking = isBlocking;
    }

    // The set-up could not run for a reason outside the system under test: no user, no browser. Kept as a flag, because
    // the inner exception is dropped when its text holds a secret.
    public bool IsBlocking { get; }
}
