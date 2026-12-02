namespace _42.Testing.UI.Automation.Runtime.Recording;

// Kind: action or verification (CallText). Because: the test's sentence for the verification (TestScope.BecauseAsync).
// Error: why the call failed (a failed verification), redacted.
public sealed record TimelineEvent(
    string Kind,
    string Name,
    string Target,
    string Text,
    double StartMs,
    double EndMs,
    bool Passed,
    string? Value = null,
    string? Expected = null,
    bool? Negated = null,
    string? Because = null,
    string? Error = null)
{
    public bool IsVerification => Kind == CallText.VerificationKind;

    // The caption of a verification: ✔ or ✘ and the test's sentence, or the generated one.
    public string Caption => $"{(Passed ? "✔" : "✘")} {Because ?? Text}";
}
