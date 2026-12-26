using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The observations of a step for the comparison: which one of the older recording is which of the newer one, and the
// lines of what they hold (output-compare.js of the recording player).
internal static partial class Observations
{
    public const string Root = "$";

    // How many lines the recording left out of an observation. It is no part of what the observation holds.
    private const string Truncated = "truncated";

    private const string CommandKind = "command";

    public static string? KindOf(JsonNode? observation)
    {
        return observation is JsonObject properties && JsonStrings.TryGetString(properties["kind"], out var kind) ? kind : null;
    }

    // Whether the recording left lines of the observation out, so a difference in them is not seen.
    public static bool IsCut(JsonNode? observation)
    {
        return observation is JsonObject properties
            && properties[Truncated] is JsonValue value
            && value.GetValueKind() == JsonValueKind.Number
            && double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture) > 0;
    }

    // The pairs of the observations of two steps in the order of the newer one, the older one's own where they were.
    // They pair by name; a command that is left over pairs with one that starts with the same words, in their order, so
    // `sform story set rst.common` and `sform story set <rst>` are one renamed command.
    public static IReadOnlyList<ObservationPair> Pair(JsonObject older, JsonObject newer, LineReader olderReader, LineReader newerReader)
    {
        var left = Keyed(older, olderReader);
        var right = Keyed(newer, newerReader);
        var pairs = right.Select(item => left.FindIndex(other => string.Equals(other.Key, item.Key, StringComparison.Ordinal))).ToArray();
        var taken = pairs.ToHashSet();
        foreach (var (index, item) in left.Index())
        {
            if (taken.Contains(index) || item.Words.Length == 0)
            {
                continue;
            }

            var to = right.Index().Where(other => pairs[other.Index] < 0 && string.Equals(other.Item.Words, item.Words, StringComparison.Ordinal)).Select(other => (int?)other.Index).FirstOrDefault();
            if (to is { } position)
            {
                pairs[position] = index;
                taken.Add(index);
            }
        }

        return
        [
            .. Merge(left.Count, pairs).Select(pair => pair switch
            {
                { Older: < 0 } => new ObservationPair(null, right[pair.Newer].Name),
                { Newer: < 0 } => new ObservationPair(left[pair.Older].Name, null),
                _ => new ObservationPair(left[pair.Older].Name, right[pair.Newer].Name, !string.Equals(left[pair.Older].Key, right[pair.Newer].Key, StringComparison.Ordinal)),
            }),
        ];
    }

    // The words of a command's name up to the first that is not [a-z][a-z-]*, without a " #n" at its end: "sform story
    // set" of "sform story set <rst> -p <organization>.<project> #2".
    public static string LeadingWords(string name)
    {
        var words = Occurrence().Replace(name, string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.TakeWhile(word => Word().IsMatch(word)));
    }

    // The lines of a whole observation: each property as "name: value", an array as "name:" and its elements indented by
    // two spaces.
    public static IReadOnlyList<string> Describe(JsonNode? observation)
    {
        if (observation is not JsonObject properties)
        {
            return [JsonText.LineOf(observation)];
        }

        var lines = new List<string>();
        foreach (var name in JsonText.NamesOf(properties).Where(name => name != Truncated))
        {
            if (properties[name] is JsonArray items)
            {
                lines.Add($"{name}:");
                lines.AddRange(items.Select(item => $"  {JsonText.LineOf(item)}"));
            }
            else
            {
                lines.Add($"{name}: {JsonText.LineOf(properties[name])}");
            }
        }

        return lines;
    }

    // The values of two observations of one kind that are to compare, with their paths and the lines of both, objects
    // property by property in the newer one's order, the older one's own after them. An array is its elements, one line
    // each, so one that is put in does not move the others; a stream that is missing is an empty one. A text that reads
    // like another kind of value on the other side is quoted: "3" is not 3.
    public static IEnumerable<(string Path, IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> ValuesOf(JsonNode? older, JsonNode? newer)
    {
        return ValuesOf(Root, (true, older), (true, newer));
    }

    // $.name for a name of letters, digits and '_' that does not start with a digit, else $['name'].
    public static string PathOf(string parent, string name)
    {
        return Identifier().IsMatch(name)
            ? $"{parent}.{name}"
            : $"{parent}['{name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}']";
    }

    [GeneratedRegex(@" #[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Occurrence();

    [GeneratedRegex(@"^[a-z][a-z-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();

    // The names of a step's observations with what they pair by: the key of the name, with its occurrence from the second
    // one on, and the leading words of a command.
    private static List<(string Name, string Key, string Words)> Keyed(JsonObject observations, LineReader reader)
    {
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var keyed = new List<(string Name, string Key, string Words)>();
        foreach (var name in JsonText.NamesOf(observations))
        {
            var key = reader.Read(name).Key;
            var occurrence = occurrences[key] = occurrences.GetValueOrDefault(key) + 1;
            var words = string.Equals(KindOf(observations[name]), CommandKind, StringComparison.Ordinal) ? LeadingWords(key) : string.Empty;
            keyed.Add((name, occurrence == 1 ? key : string.Create(CultureInfo.InvariantCulture, $"{key}\n{occurrence}"), words));
        }

        return keyed;
    }

    // The pairs of a merge of two lists in the order of the newer one, with the older one's own items where they were:
    // the index in each, -1 for the side that has none. pairs: for each newer item its pair in the older list, or -1. A
    // newer item without a pair follows the older one at its place when that has none either, so a replaced item reads as
    // removed, then added.
    private static IEnumerable<(int Older, int Newer)> Merge(int olderCount, IReadOnlyList<int> pairs)
    {
        var paired = pairs.ToHashSet();
        var next = 0;
        for (var newer = 0; newer < pairs.Count; newer++)
        {
            var older = pairs[newer];
            if (older >= 0)
            {
                for (; next < older; next++)
                {
                    if (!paired.Contains(next))
                    {
                        yield return (next, -1);
                    }
                }

                next = Math.Max(next, older + 1);
            }
            else if (next < olderCount && !paired.Contains(next))
            {
                yield return (next, -1);
                next++;
            }

            yield return (older, newer);
        }

        for (; next < olderCount; next++)
        {
            if (!paired.Contains(next))
            {
                yield return (next, -1);
            }
        }
    }

    private static IEnumerable<(string Path, IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> ValuesOf(string path, (bool Present, JsonNode? Node) older, (bool Present, JsonNode? Node) newer)
    {
        if (older.Node is not JsonObject left || newer.Node is not JsonObject right)
        {
            return [LinesOf(path, older, newer)];
        }

        return JsonText.NamesOf(right)
            .Concat(JsonText.NamesOf(left).Where(name => !right.ContainsKey(name)))
            .Where(name => path != Root || name != Truncated)
            .SelectMany(name => ValuesOf(
                PathOf(path, name),
                (left.TryGetPropertyValue(name, out var before), before),
                (right.TryGetPropertyValue(name, out var after), after)));
    }

    private static (string Path, IReadOnlyList<string> Older, IReadOnlyList<string> Newer) LinesOf(string path, (bool Present, JsonNode? Node) older, (bool Present, JsonNode? Node) newer)
    {
        static IReadOnlyList<JsonNode?> ItemsOf((bool Present, JsonNode? Node) value) => value switch
        {
            { Present: false } => [],
            { Node: JsonArray items } => [.. items],
            _ => [value.Node],
        };

        static IReadOnlyList<string> Read(IReadOnlyList<JsonNode?> items, IReadOnlyList<JsonNode?> others)
        {
            var values = others.Where(item => !JsonStrings.TryGetString(item, out _)).Select(JsonText.LineOf).ToHashSet(StringComparer.Ordinal);
            return [.. items.Select(item => JsonStrings.TryGetString(item, out var text) && values.Contains(text) ? JsonText.JsonOf(item) : JsonText.LineOf(item))];
        }

        var (left, right) = (ItemsOf(older), ItemsOf(newer));
        var (before, after) = (Read(left, right), Read(right, left));

        // A list of one value is not the value.
        if (left.Count == 1 && right.Count == 1 && (older.Node is JsonArray) != (newer.Node is JsonArray) && string.Equals(before[0], after[0], StringComparison.Ordinal))
        {
            return older.Node is JsonArray ? (path, [JsonText.LineOf(older.Node)], after) : (path, before, [JsonText.LineOf(newer.Node)]);
        }

        return (path, before, after);
    }
}
