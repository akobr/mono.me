using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

// timeline.json read back for the comparison of two recordings: what the writer wrote, and of any other file what is
// there.
public sealed class TimelineFileTests
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 25, 23, 50, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Read_HasTheRunAndTheSteps_AsTheRecordingWroteThem()
    {
        var timeline = new RecordingTimeline(
            RecordingTimeline.SchemaName,
            new TimelineTest("a/b/Run", "Sample.Tests.SampleTests", "Run", "Run", [new TimelineCase(null, "105")]),
            new TimelineRun("20261225-235000-abcd", "e9d67c158b9f", null, null, "http://127.0.0.1:4174", null, "chromium", null, "Ubuntu", null, StartedAt, 1),
            new TimelineVideo("recording.webm", 9000, new TimelineSize(1280, 800)),
            "Failed",
            [
                new TimelineStep(1, 2, "Open the form", "The form is shown", 0, 10, "Passed", [new TimelineEvent("action", "click", "button \"New\"", "click button \"New\"", 1, 2, true)]),
                new TimelineStep(2, null, "Look around", null, 10, 20, "Failed", [new TimelineEvent("verification", "visible", "text \"a\"", "text \"a\" is visible", 11, 12, false, Error: "Expect failed")]),
            ],
            [new TimelineEvent("action", "goto", "acme", "open acme", 0, 1, true)]);

        var read = TimelineFile.Read(JsonSerializer.Serialize(timeline, TimelineJsonContext.Default.RecordingTimeline));

        read.Run.ShouldBe(new TimelineFile.RunFacts("20261225-235000-abcd", "e9d67c158b9f", "http://127.0.0.1:4174", StartedAt));
        read.Run.StartedAt!.Value.Offset.ShouldBe(TimeSpan.FromHours(1));
        read.Outcome.ShouldBe("Failed");
        read.Events.ShouldBe([new TimelineFile.Event("action", "open acme", true)]);
        read.Steps.Select(step => (step.Index, step.CaseStep, step.Title, step.Expected)).ShouldBe([(1, 2, "Open the form", "The form is shown"), (2, null, "Look around", null)]);
        read.Steps[0].Events.ShouldBe([new TimelineFile.Event("action", "click button \"New\"", true)]);
        read.Steps[1].Events.ShouldBe([new TimelineFile.Event("verification", "text \"a\" is visible", false)]);
    }

    // An older writer's file, or one with members of other types, has what it has.
    [Fact]
    public void Read_IsTolerantOfWhatIsMissing_OrOfAnotherType()
    {
        var json = new JsonObject
        {
            ["schema"] = RecordingTimeline.SchemaName,
            ["run"] = new JsonObject { ["runId"] = 7, ["startedAt"] = "yesterday" },
            ["steps"] = new JsonArray(new JsonObject { ["title"] = "Open", ["caseStep"] = "2", ["events"] = "none" }, 5, null, new JsonObject { ["events"] = new JsonArray(new JsonObject(), "text") }),
        };

        var read = TimelineFile.Read(json.ToJsonString());

        read.Run.ShouldBe(new TimelineFile.RunFacts(null, null, null, null));
        (read.Outcome, read.Events.Count).ShouldBe((null, 0));
        read.Steps.Select(step => (step.Index, step.CaseStep, step.Title, step.Events.Count)).ShouldBe([(1, null, "Open", 0), (2, null, string.Empty, 1)]);
        read.Steps[1].Events.ShouldBe([new TimelineFile.Event(string.Empty, string.Empty, true)]);
        TimelineFile.Read($$"""{ "schema": "{{RecordingTimeline.SchemaName}}" }""").Steps.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.output.v1" }""", "timeline.json has the schema 42.ui-automation.output.v1, not 42.ui-automation.timeline.v1.")]
    [InlineData("""[ 1 ]""", "timeline.json must hold a JSON object.")]
    [InlineData("""{ "schema": """, "timeline.json is not valid JSON: ")]
    [InlineData("""{ "schema": "42.ui-automation.timeline.v1", "steps": [{ "title": "\ud83d" }] }""", "timeline.json is no timeline: ")]
    [InlineData("""{ "schema": "42.ui-automation.timeline.v1", "outcome": "Passed", "outcome": "Failed" }""", "timeline.json cannot be read: ")]
    public void Read_RefusesAFileOfAnotherSchema_OrNoTimeline(string json, string expected)
    {
        Should.Throw<InvalidDataException>(() => TimelineFile.Read(json)).Message.ShouldStartWith(expected);
    }
}
