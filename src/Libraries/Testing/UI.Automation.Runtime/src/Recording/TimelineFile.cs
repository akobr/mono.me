using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// A timeline.json read back for a comparison of two recordings: the facts of its run, its outcome, and its steps with
// their events. Events are those of no step. RecordingTimeline is the whole file as it is written; this reader takes
// only what a comparison needs and is tolerant of the rest: a member that is missing or of another type is null, empty
// or its default, so an older writer's file is read too.
public sealed record TimelineFile(
    TimelineFile.RunFacts Run,
    string? Outcome,
    IReadOnlyList<TimelineFile.Step> Steps,
    IReadOnlyList<TimelineFile.Event> Events)
{
    public const string FileName = "timeline.json";

    // Throws an InvalidDataException for a text that is no JSON object of the timeline's schema.
    public static TimelineFile Read(string json)
    {
        var root = ModelTest.ReadSchema(json, RecordingTimeline.SchemaName, FileName);
        try
        {
            var run = root["run"] as JsonObject;
            return new TimelineFile(
                new RunFacts(TextOf(run?["runId"]), TextOf(run?["commit"]), TextOf(run?["target"]), TimeOf(run?["startedAt"])),
                TextOf(root["outcome"]),
                [.. ObjectsOf(root["steps"]).Select(StepOf)],
                EventsOf(root["events"]));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // A JsonObject finds a name that it has twice, or a text that is no Unicode, only when it is read.
            throw new InvalidDataException($"{FileName} is no timeline: {exception.Message}", exception);
        }
    }

    private static Step StepOf(JsonObject step, int position)
    {
        return new Step(
            IntegerOf(step["index"]) ?? position + 1,
            IntegerOf(step["caseStep"]),
            TextOf(step["title"]) ?? string.Empty,
            TextOf(step["expected"]),
            EventsOf(step["events"]));
    }

    private static IReadOnlyList<Event> EventsOf(JsonNode? node)
    {
        return [.. ObjectsOf(node).Select(item => new Event(TextOf(item["kind"]) ?? string.Empty, TextOf(item["text"]) ?? string.Empty, item["passed"]?.GetValueKind() != JsonValueKind.False))];
    }

    private static IEnumerable<JsonObject> ObjectsOf(JsonNode? node)
    {
        return node is JsonArray items ? items.OfType<JsonObject>() : [];
    }

    private static string? TextOf(JsonNode? node)
    {
        return JsonStrings.TryGetString(node, out var text) ? text : null;
    }

    private static int? IntegerOf(JsonNode? node)
    {
        return node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var number) ? number : null;
    }

    // With the offset that the file has: the day of a set's name is the day in it (RecordingSetName.Create).
    private static DateTimeOffset? TimeOf(JsonNode? node)
    {
        return DateTimeOffset.TryParse(TextOf(node), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
    }

    // The run's id, the commit of the tests (Recording:Commit), the target's address, and the start of the attempt.
    public sealed record RunFacts(string? RunId, string? Commit, string? Target, DateTimeOffset? StartedAt);

    public sealed record Step(int Index, int? CaseStep, string Title, string? Expected, IReadOnlyList<Event> Events);

    // Kind: action or verification; Text: the sentence of the call (CallText).
    public sealed record Event(string Kind, string Text, bool Passed);
}
