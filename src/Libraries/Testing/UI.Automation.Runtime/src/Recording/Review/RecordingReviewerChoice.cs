namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The reviewer of a run, or why there is none (the reviews have the checks only then).
public sealed record RecordingReviewerChoice(IRecordingReviewer? Reviewer, string? Reason);
