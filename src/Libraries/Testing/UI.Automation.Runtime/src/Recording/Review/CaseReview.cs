namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// Verdict: covered, gaps or unreviewed (CaseVerdicts); Error: why the reviewer's part of this case is missing; Model:
// the model that answered for this case, when it is not the reviewer's requested model (a fallback).
public sealed record CaseReview(
    string? System,
    string Id,
    string? Title,
    string? Url,
    string Verdict,
    string Summary,
    ReviewCounts Counts,
    IReadOnlyList<CaseStepReview> Steps,
    IReadOnlyList<ExtraStep> ExtraSteps,
    string? Error = null,
    string? Model = null);
