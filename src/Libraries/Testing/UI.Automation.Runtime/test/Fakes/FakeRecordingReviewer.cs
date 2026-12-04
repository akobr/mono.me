using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A reviewer that keeps its requests and answers Review (by default: every narrated step covered); Fail makes it throw.
internal sealed class FakeRecordingReviewer : IRecordingReviewer
{
    private readonly List<RecordingReviewRequest> requests = [];

    public string Name => "FakeReview";

    public string Model => "fake-model-1";

    public Exception? Fail { get; set; }

    public Func<RecordingReviewRequest, RecordingReview>? Review { get; set; }

    public IReadOnlyList<RecordingReviewRequest> Requests
    {
        get
        {
            lock (requests)
            {
                return [.. requests];
            }
        }
    }

    public Task<RecordingReview> ReviewAsync(RecordingReviewRequest request, CancellationToken cancellationToken = default)
    {
        lock (requests)
        {
            requests.Add(request);
        }

        if (Fail is { } failure)
        {
            return Task.FromException<RecordingReview>(failure);
        }

        var review = Review?.Invoke(request) ?? new RecordingReview(
            "Every narrated step is backed.",
            [.. request.Steps.Select(step => step.CaseStep).OfType<int>().Distinct().Select(number => new StepReview(number, StepVerdict.Covered, ["a check"], []))],
            new ReviewUsage(1000, 200, 800, 0));
        return Task.FromResult(review);
    }

    // The provider of the section Recording:Review:FakeReview; Refuse makes CreateReviewer throw.
    internal sealed class Provider(FakeRecordingReviewer reviewer) : IRecordingReviewerProvider
    {
        public string Name => reviewer.Name;

        public string? Refuse { get; init; }

        public IConfiguration? Section { get; private set; }

        public IRecordingReviewer CreateReviewer(IServiceProvider services, IConfiguration section)
        {
            if (Refuse is { } message)
            {
                throw new InvalidOperationException(message);
            }

            Section = section;
            return reviewer;
        }
    }
}
