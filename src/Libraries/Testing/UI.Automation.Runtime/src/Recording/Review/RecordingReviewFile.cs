namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// review.json, the QA review of a recorded test: for each case it links, each case step's verdict with the evidence, the
// gaps and the checks that need no model (RecordingReviewBuilder). Reviewer: who judged the steps (null: the checks
// only); Error: why no reviewer judged them at all.
public sealed record RecordingReviewFile(
    string Schema,
    ReviewedTest Test,
    string? Commit,
    DateTimeOffset ReviewedAt,
    ReviewerRecord? Reviewer,
    string? Error,
    IReadOnlyList<CaseReview> Cases)
{
    public const string SchemaName = "42.ui-automation.review.v1";

    public const string FileName = "review.json";
}
