namespace _42.Testing.UI.Automation;

// Reviews a recorded test against one of its cases: for each step of the case, whether the verifications of the
// recording back what the step promises, with the evidence and the gaps (e.g. Claude through the Messages API). Called
// once per case of a recorded test that passed. Throws a RecordingReviewException when it cannot review (a refusal, an
// answer it cannot read); the runtime keeps the review's checks then.
public interface IRecordingReviewer
{
    // The reviewer's name, as in its section Recording:Review:<Name>.
    string Name { get; }

    // The model that reviews, for the review's record.
    string Model { get; }

    Task<RecordingReview> ReviewAsync(RecordingReviewRequest request, CancellationToken cancellationToken = default);
}
