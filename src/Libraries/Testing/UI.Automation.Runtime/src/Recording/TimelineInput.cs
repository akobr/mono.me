namespace _42.Testing.UI.Automation.Runtime.Recording;

// What the timeline needs besides the trace: the test, the run, the video file and the frame size it asked for, the
// steps the test started, and its outcome (the last step of a test that did not pass is Failed). Cases: the test's cases
// with their titles and links; by default the test's links alone.
public sealed record TimelineInput(
    TestIdentity Test,
    TimelineRun Run,
    string VideoFile,
    TimelineSize Size,
    IReadOnlyList<RecordedStep> Steps,
    TestOutcome Outcome,
    string? SourceHash = null,
    TimelineSource? Source = null,
    IReadOnlyList<TimelineCase>? Cases = null);
