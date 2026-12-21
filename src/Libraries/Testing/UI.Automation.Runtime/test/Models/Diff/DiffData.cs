using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// Output models for the diff's tests.
internal static class DiffData
{
    public static readonly IEqualityComparer<OutputChange> ChangeComparer = new OutputChangeComparer();

    public static readonly IEqualityComparer<(string?, IReadOnlyList<string>, IReadOnlyList<string>)> ValueComparer = new LinesComparer();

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

    public static JsonObject Command(int exitCode, params string[] stdout)
    {
        return new JsonObject { ["kind"] = "command", ["exitCode"] = exitCode, ["stdout"] = new JsonArray([.. stdout.Select(line => (JsonNode)line)]) };
    }

    public static JsonObject Value(JsonNode? value)
    {
        return new JsonObject { ["kind"] = "value", ["value"] = value };
    }

    private sealed class OutputChangeComparer : IEqualityComparer<OutputChange>
    {
        public bool Equals(OutputChange? x, OutputChange? y)
        {
            return x is not null && y is not null
                && (x.Kind, x.Step, x.Observation, x.PreviousObservation, x.Path) == (y.Kind, y.Step, y.Observation, y.PreviousObservation, y.Path)
                && x.Before.SequenceEqual(y.Before, StringComparer.Ordinal)
                && x.After.SequenceEqual(y.After, StringComparer.Ordinal);
        }

        public int GetHashCode(OutputChange obj)
        {
            return HashCode.Combine(obj.Kind, obj.Step, obj.Observation);
        }
    }

    private sealed class LinesComparer : IEqualityComparer<(string?, IReadOnlyList<string>, IReadOnlyList<string>)>
    {
        public bool Equals((string?, IReadOnlyList<string>, IReadOnlyList<string>) x, (string?, IReadOnlyList<string>, IReadOnlyList<string>) y)
        {
            return x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2, StringComparer.Ordinal) && x.Item3.SequenceEqual(y.Item3, StringComparer.Ordinal);
        }

        public int GetHashCode((string?, IReadOnlyList<string>, IReadOnlyList<string>) obj)
        {
            return obj.Item1?.GetHashCode(StringComparison.Ordinal) ?? 0;
        }
    }
}
