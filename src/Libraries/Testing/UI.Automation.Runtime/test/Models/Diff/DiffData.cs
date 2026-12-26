using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// Output models, and the timelines next to them, for the diff's tests.
internal static class DiffData
{
    public static OutputModelFile Model(params OutputStep[] steps)
    {
        return Model(TestData.Identity("Restore", new TestCaseLink("489", null)), steps);
    }

    public static OutputModelFile Model(TestIdentity test, IReadOnlyList<OutputStep> steps, string? layout = null, int attempt = 1, TestOutcome outcome = TestOutcome.Passed)
    {
        return new OutputModelFile(ModelTest.Of(test), attempt, layout, outcome, steps);
    }

    public static OutputStep Step(int index, int? caseStep, string title, params (string Name, JsonObject Value)[] observations)
    {
        var observed = new JsonObject();
        foreach (var (name, value) in observations)
        {
            observed[name] = value;
        }

        return new OutputStep(index, caseStep, title, observed);
    }

    public static OutputStep Copy(OutputStep step)
    {
        return step with { Observations = step.Observations.DeepClone().AsObject() };
    }

    // A recording whose timeline has the steps of its output model, without expected results and events.
    public static ComparedRecording Recording(params OutputStep[] steps)
    {
        return Recording("Passed", steps);
    }

    public static ComparedRecording Recording(string outcome, OutputStep[] steps)
    {
        var narrated = steps.Where(step => step.Index > 0).Select(step => new TimelineFile.Step(step.Index, step.CaseStep, step.Title, null, []));
        return new ComparedRecording(Model(steps), new TimelineFile(new TimelineFile.RunFacts(null, null, null, null), outcome, [.. narrated], []));
    }

    // The timeline.json next to an output model, with the steps of the model.
    public static string TimelineOf(OutputModelFile model, DateTimeOffset? startedAt = null, string? commit = null)
    {
        var steps = model.Steps.Where(step => step.Index > 0).Select(step => (JsonNode)new JsonObject { ["index"] = step.Index, ["caseStep"] = step.CaseStep, ["title"] = step.Title });
        return new JsonObject
        {
            ["schema"] = RecordingTimeline.SchemaName,
            ["run"] = new JsonObject { ["commit"] = commit, ["startedAt"] = startedAt },
            ["outcome"] = model.Outcome.ToString(),
            ["steps"] = new JsonArray([.. steps]),
        }.ToJsonString();
    }

    public static JsonObject Command(int exitCode, params string[] stdout)
    {
        return new JsonObject { ["kind"] = "command", ["exitCode"] = exitCode, ["stdout"] = Lines(stdout) };
    }

    public static JsonObject Value(JsonNode? value)
    {
        return new JsonObject { ["kind"] = "value", ["value"] = value };
    }

    public static JsonObject Page(params string[] aria)
    {
        return new JsonObject { ["kind"] = "aria", ["aria"] = Lines(aria) };
    }

    public static JsonObject Url(string url)
    {
        return new JsonObject { ["kind"] = "url", ["url"] = url };
    }

    private static JsonArray Lines(string[] lines)
    {
        return new JsonArray([.. lines.Select(line => (JsonNode)line)]);
    }
}
