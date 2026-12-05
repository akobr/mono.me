namespace _42.Testing.UI.Automation;

// The verdict of a case step (Number, 1-based as the case shows it), the verifications that back it, quoted as the
// recording words them, and what the step promises that nothing checks.
public sealed record StepReview(int Number, StepVerdict Verdict, IReadOnlyList<string> Evidence, IReadOnlyList<string> Gaps);
