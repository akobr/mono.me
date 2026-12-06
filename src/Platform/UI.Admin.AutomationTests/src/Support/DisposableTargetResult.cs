namespace _42.Platform.UI.Admin.AutomationTests.Support;

// What DisposableTargets.DeleteAndPurgeAsync did with a disposable project or organization.
public enum DisposableTargetResult
{
    // Deleted (now or before) and its purge asked for; the worker removes it within minutes.
    Purging,

    // Not there any more: purged, or never created.
    Gone,

    // The API asks for a sign-in within its step-up window: left for the maintenance purge.
    StepUpRequired,

    // No answer within Target:ApiWriteTimeoutMs: it may still finish on the server; left for the maintenance purge.
    NoAnswer,

    // Any other answer.
    Refused,
}
