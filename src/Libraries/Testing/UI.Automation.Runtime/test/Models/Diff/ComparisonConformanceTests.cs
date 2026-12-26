using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using NJsonSchema;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The shared vectors of comparing two recordings, src/Libraries/Testing/conformance, through the output report's code.
// The recording player runs the same files (docs/42for.net/test/comparison-conformance.test.mjs), so the table of a pull
// request and the page it links to say the same. The report compares the texts, the steps and the outputs; the
// transcripts and the inputs of comparisons.json are the player's alone.
public sealed class ComparisonConformanceTests
{
    // A kind that the suite adds fails until it is run here.
    private static readonly string[] RunKinds = ["rules", "normalize", "steps", "outputs", "comparisons"];

    // The test that the models of a vector leave out.
    private static readonly JsonObject Test = JsonSerializer.SerializeToNode(ModelTest.Of(TestData.Identity("Vector")), ModelTest.FileOptions)!.AsObject();

    public static TheoryData<string> Files()
    {
        return new TheoryData<string>(ComparisonConformanceFiles.Listed().Select(file => file.Path));
    }

    public static TheoryData<string, string> Normalize() => ComparisonConformanceFiles.Vectors("normalize");

    public static TheoryData<string, string> Steps() => ComparisonConformanceFiles.Vectors("steps");

    public static TheoryData<string, string> Outputs() => ComparisonConformanceFiles.Vectors("outputs");

    public static TheoryData<string, string> Comparisons() => ComparisonConformanceFiles.Vectors("comparisons");

    [Fact]
    public void EveryFile_IsListed_WithAKindThatIsRunHere()
    {
        var listed = ComparisonConformanceFiles.Listed();
        var vectorFiles = ComparisonConformanceFiles.Embedded.Where(path => path != ComparisonConformanceFiles.Manifest
            && !path.StartsWith(ComparisonConformanceFiles.SchemaFolder, StringComparison.Ordinal)
            && !path.StartsWith(ComparisonConformanceFiles.RecordingFolder, StringComparison.Ordinal));

        listed.Select(file => file.Path).ShouldBe(vectorFiles, ignoreOrder: true);
        foreach (var (path, kind) in listed)
        {
            RunKinds.ShouldContain(kind, $"{path} has the kind {kind}, which this runner does not know.");
        }

        RunKinds.ShouldBeSubsetOf(listed.Select(file => file.Kind));
    }

    [Fact]
    public async Task TheManifest_MatchesItsSchema()
    {
        await ShouldMatchAsync(ComparisonConformanceFiles.Manifest, "suite");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task EveryFile_MatchesTheSchemaOfItsKind(string path)
    {
        await ShouldMatchAsync(path, ComparisonConformanceFiles.Listed().Single(file => file.Path == path).Kind);
    }

    [Fact]
    public void Rules_AreTheSharedOnes()
    {
        var path = ComparisonConformanceFiles.Listed().Single(file => file.Kind == "rules").Path;

        ComparisonRules.ReadText().ShouldBe(ComparisonConformanceFiles.ReadText(path));
        ComparisonRules.Shared.Steps.Threshold.ShouldBe(ComparisonConformanceFiles.Read(path)["steps"]!["threshold"]!.GetValue<double>());
        ComparisonRules.Shared.Patterns.Count.ShouldBe(ComparisonConformanceFiles.Read(path)["patterns"]!.AsArray().Count);
    }

    [Theory]
    [MemberData(nameof(Normalize))]
    public void Normalize_GivesTheExpectedText_AndTheGeneratedNamesInIt(string path, string name)
    {
        var vector = ComparisonConformanceFiles.Vector(path, name);
        var run = vector["run"];
        var text = new ComparisonText(InputOf(vector["input"]), run?["runId"]?.GetValue<string>(), run?["target"]?.GetValue<string>(), vector["named"]?.GetValue<bool>() ?? true);
        var names = new List<string>();

        text.Normalize(vector["text"]!.GetValue<string>(), names).ShouldBe(vector["expected"]!.GetValue<string>());
        names.ShouldBe(vector["names"]?.AsArray().Select(item => item!.GetValue<string>()) ?? []);
    }

    // A pair of two preparations says nothing: each recording has one, also an empty one.
    [Theory]
    [MemberData(nameof(Steps))]
    public void Steps_PairAsExpected(string path, string name)
    {
        var vector = ComparisonConformanceFiles.Vector(path, name);

        var (steps, _, note) = OutputModelDiff.Rows(RecordingOf(vector["older"], null, null), RecordingOf(vector["newer"], null, null));

        note.ShouldBeNull();
        steps.Select(PairOf).Where(row => row != (0, 0, "paired")).ShouldBe(
            vector["rows"]!.AsArray().Select(row => (IndexOf(row!["older"]), IndexOf(row["newer"]), row["how"]!.GetValue<string>())).Where(row => row != (0, 0, "paired")));
    }

    [Theory]
    [MemberData(nameof(Outputs))]
    public void Outputs_DifferAsExpected(string path, string name)
    {
        var vector = ComparisonConformanceFiles.Vector(path, name);
        var (older, newer) = (SideOf(vector["older"]!), SideOf(vector["newer"]!));

        ShouldBeSame(OutputModelDiff.Rows(older, newer).Outputs.Select(OutputOf), vector["rows"]!.AsArray());
        OutputModelDiff.Compare(older, newer).Count.ShouldBe(vector["count"]!.GetValue<int>());
    }

    // The statuses of a row that the player takes from the transcript as well ("changed") are pairs here.
    [Theory]
    [MemberData(nameof(Comparisons))]
    public void Comparisons_HaveTheExpectedSteps_AndOutputs(string path, string name)
    {
        var vector = ComparisonConformanceFiles.Vector(path, name);
        var expected = vector["expected"]!.AsObject();
        var (older, newer) = (ReadSet(vector["older"]!.GetValue<string>()), ReadSet(vector["newer"]!.GetValue<string>()));
        var (steps, outputs, note) = OutputModelDiff.Rows(older, newer);
        var rows = expected["rows"]!.AsArray().Select(row => row!.AsObject()).ToList();

        if (expected["borrowed"] is { } borrowed)
        {
            // The player gives a recording without steps those of the other one and compares no output. The report has only
            // the output to show, so it pairs the steps by their numbers and says so.
            note.ShouldBe($"the steps are paired by their numbers: the timeline of the {(borrowed.GetValue<string>() == "older" ? "base" : "head")} has no steps");
            steps.Select(PairOf).ShouldBe(rows.Select(row => IndexOf(row["newer"]) == 0 ? (0, 0, "paired") : ((int?)null, IndexOf(row["newer"]), "added")));
            rows.ShouldAllBe(row => row["output"] == null);
            return;
        }

        note.ShouldBeNull();
        steps.Select(PairOf).ShouldBe(rows.Select(row => (IndexOf(row["older"]), IndexOf(row["newer"]), row["status"]!.GetValue<string>() is var status and not ("same" or "changed") ? status : "paired")));
        ShouldBeSame(outputs.Select(OutputOf), rows.Where(row => row["output"] is not null).Select(OutputWithStep));

        static JsonObject OutputWithStep(JsonObject row)
        {
            var output = row["output"]!.DeepClone().AsObject();
            output["step"] = row["newer"]!.DeepClone();
            return output;
        }
    }

    [Theory]
    [MemberData(nameof(Comparisons))]
    public void Comparisons_WithItselfAndTheOtherWayRound(string path, string name)
    {
        var vector = ComparisonConformanceFiles.Vector(path, name);
        var (older, newer) = (ReadSet(vector["older"]!.GetValue<string>()), ReadSet(vector["newer"]!.GetValue<string>()));
        foreach (var side in new[] { older, newer })
        {
            var same = OutputModelDiff.Compare(side, side);

            same.Changes.ShouldBeEmpty("a recording has no difference from itself");
            same.PairingNote.ShouldBeNull();
        }

        var (there, back) = (OutputModelDiff.Compare(older, newer), OutputModelDiff.Compare(newer, older));
        back.Changes.Count(change => change.Kind == OutputChangeKind.StepAdded).ShouldBe(there.Changes.Count(change => change.Kind == OutputChangeKind.StepRemoved));
        back.Changes.Count(change => change.Kind == OutputChangeKind.StepRemoved).ShouldBe(there.Changes.Count(change => change.Kind == OutputChangeKind.StepAdded));
    }

    private static async Task ShouldMatchAsync(string path, string kind)
    {
        var schema = await JsonSchema.FromJsonAsync(ComparisonConformanceFiles.ReadText($"{ComparisonConformanceFiles.SchemaFolder}{kind}.schema.json"), TestContext.Current.CancellationToken);

        schema.Validate(ComparisonConformanceFiles.ReadText(path)).Select(error => $"{error.Path}: {error.Kind}").ShouldBeEmpty();
    }

    private static ComparedRecording ReadSet(string name)
    {
        JsonNode? Part(string kind)
        {
            var path = $"{ComparisonConformanceFiles.RecordingFolder}{name}/{name}.{kind}.json";
            return ComparisonConformanceFiles.Embedded.Contains(path) ? ComparisonConformanceFiles.Read(path) : null;
        }

        return RecordingOf(Part("timeline"), Part("input"), Part("output"));
    }

    private static ComparedRecording SideOf(JsonNode side)
    {
        return RecordingOf(side["timeline"], side["input"], side["output"]);
    }

    // A recording by the readers of its files. A vector holds only the members that matter, so the schema, and what an
    // output or an input model must have, are added; a set without an output model gets an empty one.
    private static ComparedRecording RecordingOf(JsonNode? timeline, JsonNode? input, JsonNode? output)
    {
        return new ComparedRecording(
            OutputModelFile.Read(Whole(output ?? new JsonObject { ["steps"] = new JsonArray() }, OutputModelFile.SchemaName)),
            timeline is null ? null : TimelineFile.Read(Whole(timeline, RecordingTimeline.SchemaName)),
            InputOf(input));
    }

    private static InputModelFile? InputOf(JsonNode? input)
    {
        if (input is null)
        {
            return null;
        }

        var file = input.DeepClone().AsObject();
        file.TryAdd("placeholders", new JsonObject());
        file.TryAdd("run", new JsonObject());
        return InputModelFile.Read(Whole(file, InputModelFile.SchemaName));
    }

    private static string Whole(JsonNode part, string schema)
    {
        var file = part.DeepClone().AsObject();
        file.TryAdd("schema", schema);
        file.TryAdd("test", Test.DeepClone());
        return file.ToJsonString();
    }

    private static int? IndexOf(JsonNode? step)
    {
        return step?.GetValue<int>();
    }

    private static (int? Older, int? Newer, string How) PairOf(StepRow row)
    {
        var how = row.Status == StepStatus.NotReached ? "not-reached" : JsonNamingPolicy.CamelCase.ConvertName(row.Status.ToString());
        return (row.Older?.Step.Index, row.Newer?.Step.Index, how);
    }

    // A row as the vectors write it: only what says something, no null, no default and no empty list but the blocks and
    // their lines.
    private static JsonObject OutputOf(OutputRow row)
    {
        var output = new JsonObject
        {
            ["step"] = row.Step.Step.Index,
            ["blocks"] = new JsonArray([.. row.Blocks.Select(BlockOf)]),
        };
        if (row.Page is { } page)
        {
            var change = new JsonObject { ["older"] = page.Older.Line, ["newer"] = page.Newer.Line };
            AddUnless(change, "again", page.Again?.Index, page.Again is null);
            output["page"] = change;
        }

        AddUnless(output, "again", new JsonArray([.. row.Again.Select(AgainOf)]), row.Again.Count == 0);
        AddUnless(output, "cut", Texts(row.Cut), row.Cut.Count == 0);
        return output;
    }

    private static JsonObject AgainOf((OutputChangeStep From, bool Near) again)
    {
        var node = new JsonObject { ["from"] = again.From.Index };
        AddUnless(node, "near", true, !again.Near);
        return node;
    }

    private static JsonObject BlockOf(OutputBlock block)
    {
        var (value, lines) = (block.Value, block.Lines);
        var change = value.Kind switch
        {
            OutputChangeKind.Lines => "lines",
            OutputChangeKind.Added => "added",
            OutputChangeKind.Removed => "removed",
            OutputChangeKind.AnotherKind => "kind",
            OutputChangeKind.Renamed => "renamed",
            _ => throw new InvalidOperationException($"{value.Kind} is no change of an observation."),
        };
        var node = new JsonObject
        {
            ["observation"] = value.Observation,
            ["removed"] = Texts(lines.Removed.Select(line => line.Line)),
            ["added"] = Texts(lines.Added.Select(line => line.Line)),
        };
        AddUnless(node, "previous", value.Previous, value.Previous is null);
        AddUnless(node, "path", value.Path, value.Path is null);
        AddUnless(node, "change", change, change == "lines");
        AddUnless(node, "why", JsonNamingPolicy.CamelCase.ConvertName($"{lines.Why}"), lines.Why is null);
        AddUnless(node, "toast", true, !lines.Toast);
        AddUnless(node, "counts", false, block.Counts);
        AddUnless(node, "alsoIn", Indexes(block.AlsoIn), block.AlsoIn.Count == 0);
        AddUnless(node, "nearlyIn", Indexes(block.NearlyIn), block.NearlyIn.Count == 0);
        return node;
    }

    private static void AddUnless(JsonObject target, string name, JsonNode? value, bool isDefault)
    {
        if (!isDefault)
        {
            target[name] = value;
        }
    }

    private static JsonArray Texts(IEnumerable<string> texts)
    {
        return new JsonArray([.. texts.Select(text => (JsonNode)text)]);
    }

    private static JsonArray Indexes(IEnumerable<OutputChangeStep> steps)
    {
        return new JsonArray([.. steps.Select(step => (JsonNode)step.Index)]);
    }

    // Row by row with the names in one order, so a failure shows the row that differs.
    private static void ShouldBeSame(IEnumerable<JsonNode?> found, IEnumerable<JsonNode?> expected)
    {
        found.Select(TextOf).ShouldBe(expected.Select(TextOf));
    }

    private static string TextOf(JsonNode? node)
    {
        return Sorted(node)?.ToJsonString(ModelTest.FileOptions) ?? "null";
    }

    private static JsonNode? Sorted(JsonNode? node)
    {
        return node switch
        {
            JsonObject value => new JsonObject(value.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => KeyValuePair.Create(pair.Key, Sorted(pair.Value)))),
            JsonArray items => new JsonArray([.. items.Select(Sorted)]),
            _ => node?.DeepClone(),
        };
    }
}
