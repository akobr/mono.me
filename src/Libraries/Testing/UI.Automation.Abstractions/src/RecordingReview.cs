namespace _42.Testing.UI.Automation;

// A reviewer's review of a recorded test against one case: a short summary and a verdict per case step it judged, with
// what the model used (null when unknown) and the model that answered (a fallback model may answer for the requested
// one; null when the reviewer does not say).
public sealed record RecordingReview(string Summary, IReadOnlyList<StepReview> Steps, ReviewUsage? Usage = null, string? Model = null);
