namespace _42.Testing.UI.Automation;

// An action or a verification of the recorded test. Text: what the recording says was done or checked; Because: the
// test's own sentence for a verification; Value: what was typed or compared; Error: why it failed.
public sealed record ReviewedEvent(bool IsVerification, string Text, bool Passed, string? Because = null, string? Value = null, string? Error = null);
