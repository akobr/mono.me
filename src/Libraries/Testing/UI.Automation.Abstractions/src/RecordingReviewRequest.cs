namespace _42.Testing.UI.Automation;

// What a reviewer gets of a recorded test and one of its cases: the case with every step's action and expected result,
// what the test did before its first step (Preparation), and its steps in order with their actions and verifications,
// as the recording's timeline words them.
public sealed record RecordingReviewRequest(
    TestIdentity Test,
    RecordingMedium Medium,
    TestCaseDetails Case,
    IReadOnlyList<ReviewedEvent> Preparation,
    IReadOnlyList<ReviewedStep> Steps);
