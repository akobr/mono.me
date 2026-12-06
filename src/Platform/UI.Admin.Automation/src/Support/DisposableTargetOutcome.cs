namespace _42.Platform.UI.Admin.Automation.Support;

// What DisposableTargets.DeleteAndPurgeAsync did with a target, and the API's words for it.
public sealed record DisposableTargetOutcome(DisposableTargetResult Result, string Detail);
