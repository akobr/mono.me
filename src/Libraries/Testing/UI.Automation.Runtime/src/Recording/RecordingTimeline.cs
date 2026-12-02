namespace _42.Testing.UI.Automation.Runtime.Recording;

// timeline.json, the source of a recording's captions, chapters and SRT: the test, the run, the video, and the steps
// with their actions and verifications on the video's clock (milliseconds from its first frame). Events of no step
// (before the first Step, or of a test without steps) are in Events.
public sealed record RecordingTimeline(
    string Schema,
    TimelineTest Test,
    TimelineRun Run,
    TimelineVideo Video,
    string Outcome,
    IReadOnlyList<TimelineStep> Steps,
    IReadOnlyList<TimelineEvent> Events)
{
    public const string SchemaName = "42.ui-automation.timeline.v1";

    // Every event, in the order of the video.
    public IEnumerable<TimelineEvent> AllEvents => Events.Concat(Steps.SelectMany(step => step.Events)).OrderBy(item => item.StartMs);
}
