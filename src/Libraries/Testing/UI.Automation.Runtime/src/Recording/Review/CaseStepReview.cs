namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// A step of the case: its action and expected result, whether the test narrates it (Step(n, …)) and with how many
// verifications, its verdict (StepVerdicts), the verifications that back it, the gaps, and the checks.
public sealed record CaseStepReview(
    int Number,
    string Action,
    string? Expected,
    bool Narrated,
    int Verifications,
    int FailedVerifications,
    string Verdict,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> Gaps,
    IReadOnlyList<string> Checks);
