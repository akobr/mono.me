using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Compares the output models of one test, a base (before) and a head (after); pure. Steps pair by their case step and its
// occurrence (the second step 2 with the second step 2), a step without a number by its title and occurrence, the
// preparation with the preparation. Observations pair by name; in one step, the command observations left over then
// pair when their leading words are equal, in their order, so `sform story set rst.common` and `sform story set <rst>`
// are one renamed command. Values compare property by property; an array is one change with its elements as lines (a
// string as it is, anything else as compact JSON), so an inserted object does not move every element after it, and a
// stream that is missing counts as an empty array. A step or observation that is added or removed is one change, and so
// is an observation whose kind changed.
public static partial class OutputModelDiff
{
    public const string PreparationStep = "Preparation";

    private const string Root = "$";

    // Compact JSON with the relaxed encoder, so a line shows <rst> and not \u003Crst\u003E.
    private static readonly JsonSerializerOptions LineOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static OutputDiff Compare(OutputModelFile before, OutputModelFile after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var baseSteps = Keyed(before.Steps);
        var headSteps = Keyed(after.Steps);
        var byKey = baseSteps.Select((step, index) => (step.Key, index)).ToDictionary(item => item.Key, item => item.index, StringComparer.Ordinal);
        var pairs = headSteps.Select(step => byKey.GetValueOrDefault(step.Key, -1)).ToArray();

        var changes = new List<OutputChange>();
        foreach (var (b, a) in Merge(baseSteps.Count, pairs))
        {
            if (b < 0)
            {
                var added = headSteps[a];
                changes.Add(new OutputChange(OutputChangeKind.Added, added.Label, null, null, null, [], Names(added.Step)));
            }
            else if (a < 0)
            {
                var removed = baseSteps[b];
                changes.Add(new OutputChange(OutputChangeKind.Removed, removed.Label, null, null, null, Names(removed.Step), []));
            }
            else
            {
                CompareStep(headSteps[a].Label, baseSteps[b].Step, headSteps[a].Step, changes);
            }
        }

        return new OutputDiff(changes);
    }

    // The words of a command's name up to the first that is not [a-z][a-z-]*, without a " #n" at its end: "sform story
    // set" of "sform story set <rst> -p <organization>.<project> #2".
    internal static string LeadingWords(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var words = Occurrence().Replace(name, string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.TakeWhile(word => Word().IsMatch(word)));
    }

    // The lines of a value in a change: an array's elements (a string as it is, anything else as compact JSON), a string
    // as it is, anything else as compact JSON; nothing for a missing value.
    internal static IReadOnlyList<string> LinesOf(JsonNode? node, bool present = true)
    {
        if (!present)
        {
            return [];
        }

        return node is JsonArray array ? [.. array.Select(Line)] : [Line(node)];
    }

    // The lines of a whole observation, for one that is added or removed: each property as "name: value", an array as
    // "name:" and its elements indented by two spaces.
    internal static IReadOnlyList<string> Describe(JsonNode? observation)
    {
        if (observation is not JsonObject properties)
        {
            return [Line(observation)];
        }

        var lines = new List<string>();
        foreach (var (name, value) in properties)
        {
            if (value is JsonArray array)
            {
                lines.Add($"{name}:");
                lines.AddRange(array.Select(item => $"  {Line(item)}"));
            }
            else
            {
                lines.Add($"{name}: {Line(value)}");
            }
        }

        return lines;
    }

    // $.name for a name of letters, digits and '_' that does not start with a digit, else $['name'].
    internal static string PathOf(string parent, string name)
    {
        return Identifier().IsMatch(name)
            ? $"{parent}.{name}"
            : $"{parent}['{name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}']";
    }

    // The pairs of a merge of two lists in the order of the second (after), with the first's own items where they were:
    // (index in before, index in after), -1 for the side that has none. pairs: for each item of after, its pair in
    // before or -1. An item of after without a pair follows the item of before at its place when that has none either,
    // so a replaced item reads as removed, then added.
    internal static IEnumerable<(int Before, int After)> Merge(int beforeCount, IReadOnlyList<int> pairs)
    {
        var paired = new bool[beforeCount];
        foreach (var pair in pairs.Where(pair => pair >= 0))
        {
            paired[pair] = true;
        }

        var next = 0;
        for (var after = 0; after < pairs.Count; after++)
        {
            var before = pairs[after];
            if (before >= 0)
            {
                for (; next < before; next++)
                {
                    if (!paired[next])
                    {
                        yield return (next, -1);
                    }
                }

                next = Math.Max(next, before + 1);
            }
            else if (next < beforeCount && !paired[next])
            {
                yield return (next, -1);
                next++;
            }

            yield return (before, after);
        }

        for (; next < beforeCount; next++)
        {
            if (!paired[next])
            {
                yield return (next, -1);
            }
        }
    }

    [GeneratedRegex(@" #\d+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Occurrence();

    [GeneratedRegex(@"^[a-z][a-z-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();

    private static string Line(JsonNode? node)
    {
        return JsonStrings.TryGetString(node, out var text) ? text : node?.ToJsonString(LineOptions) ?? "null";
    }

    // The steps with their keys and labels: the preparation, a case step and its occurrence, or a title and its
    // occurrence.
    private static List<KeyedStep> Keyed(IReadOnlyList<OutputStep> steps)
    {
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var keyed = new List<KeyedStep>();
        foreach (var step in steps)
        {
            var (key, label) = step switch
            {
                { Index: 0 } => ("preparation", PreparationStep),
                { CaseStep: { } number } => (string.Create(CultureInfo.InvariantCulture, $"step:{number}"), string.Create(CultureInfo.InvariantCulture, $"Step {number}")),
                _ => ($"title:{step.Title}", step.Title),
            };

            var occurrence = occurrences[key] = occurrences.GetValueOrDefault(key) + 1;
            keyed.Add(occurrence == 1
                ? new KeyedStep(key, label, step)
                : new KeyedStep(string.Create(CultureInfo.InvariantCulture, $"{key}#{occurrence}"), string.Create(CultureInfo.InvariantCulture, $"{label} #{occurrence}"), step));
        }

        return keyed;
    }

    private static IReadOnlyList<string> Names(OutputStep step)
    {
        return [.. step.Observations.Select(pair => pair.Key)];
    }

    private static void CompareStep(string label, OutputStep before, OutputStep after, List<OutputChange> changes)
    {
        var baseNames = before.Observations.Select(pair => pair.Key).ToList();
        var headNames = after.Observations.Select(pair => pair.Key).ToList();
        var pairs = headNames.Select(name => baseNames.IndexOf(name)).ToArray();

        // The commands left over pair by their leading words, each at most once, in their order.
        var taken = pairs.Where(pair => pair >= 0).ToHashSet();
        for (var b = 0; b < baseNames.Count; b++)
        {
            if (taken.Contains(b) || !IsCommand(before.Observations[baseNames[b]]) || LeadingWords(baseNames[b]) is not { Length: > 0 } words)
            {
                continue;
            }

            for (var a = 0; a < headNames.Count; a++)
            {
                if (pairs[a] < 0 && IsCommand(after.Observations[headNames[a]]) && string.Equals(LeadingWords(headNames[a]), words, StringComparison.Ordinal))
                {
                    pairs[a] = b;
                    taken.Add(b);
                    break;
                }
            }
        }

        foreach (var (b, a) in Merge(baseNames.Count, pairs))
        {
            if (b < 0)
            {
                changes.Add(new OutputChange(OutputChangeKind.Added, label, headNames[a], null, null, [], Describe(after.Observations[headNames[a]])));
                continue;
            }

            if (a < 0)
            {
                changes.Add(new OutputChange(OutputChangeKind.Removed, label, baseNames[b], null, null, Describe(before.Observations[baseNames[b]]), []));
                continue;
            }

            var name = headNames[a];
            var previous = string.Equals(baseNames[b], name, StringComparison.Ordinal) ? null : baseNames[b];
            var count = changes.Count;
            CompareObservation(label, name, previous, before.Observations[baseNames[b]], after.Observations[name], changes);
            if (previous is not null && changes.Count == count)
            {
                changes.Add(new OutputChange(OutputChangeKind.Changed, label, name, previous, null, [previous], [name]));
            }
        }
    }

    private static void CompareObservation(string step, string name, string? previous, JsonNode? before, JsonNode? after, List<OutputChange> changes)
    {
        if (JsonNode.DeepEquals(before, after))
        {
            return;
        }

        if (!string.Equals(KindOf(before), KindOf(after), StringComparison.Ordinal))
        {
            changes.Add(new OutputChange(OutputChangeKind.Changed, step, name, previous, null, Describe(before), Describe(after)));
            return;
        }

        CompareValue(step, name, previous, Root, before, true, after, true, changes);
    }

    // One value inside an observation: objects property by property in the head's order (the base's own ones after
    // them), arrays as lines, anything else as its text. A missing value beside an array is an empty array.
    private static void CompareValue(
        string step,
        string name,
        string? previous,
        string path,
        JsonNode? before,
        bool beforePresent,
        JsonNode? after,
        bool afterPresent,
        List<OutputChange> changes)
    {
        if (beforePresent == afterPresent && JsonNode.DeepEquals(before, after))
        {
            return;
        }

        if (before is JsonObject baseObject && after is JsonObject headObject)
        {
            foreach (var (key, value) in headObject)
            {
                var present = baseObject.TryGetPropertyValue(key, out var old);
                CompareValue(step, name, previous, PathOf(path, key), old, present, value, true, changes);
            }

            foreach (var (key, value) in baseObject.Where(pair => !headObject.ContainsKey(pair.Key)).ToList())
            {
                CompareValue(step, name, previous, PathOf(path, key), value, true, null, false, changes);
            }

            return;
        }

        var beforeLines = !beforePresent && after is JsonArray ? [] : LinesOf(before, beforePresent);
        var afterLines = !afterPresent && before is JsonArray ? [] : LinesOf(after, afterPresent);
        if (beforeLines.SequenceEqual(afterLines, StringComparer.Ordinal) && (before is JsonArray || after is JsonArray) && (!beforePresent || !afterPresent))
        {
            // A missing stream and an empty one are the same.
            return;
        }

        changes.Add(new OutputChange(OutputChangeKind.Changed, step, name, previous, path, beforeLines, afterLines));
    }

    private static bool IsCommand(JsonNode? observation)
    {
        return string.Equals(KindOf(observation), "command", StringComparison.Ordinal);
    }

    private static string? KindOf(JsonNode? observation)
    {
        return observation is JsonObject properties && JsonStrings.TryGetString(properties["kind"], out var kind) ? kind : null;
    }

    private sealed record KeyedStep(string Key, string Label, OutputStep Step);
}
