using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.Models;

// Two property names of one object that map to one name: the object's JSON path, the first and the later original name,
// the mapped name, and the later name's occurrence (2 for the second).
internal readonly record struct JsonNameClash(string Path, string First, string Second, string Mapped, int Occurrence);

// The one walk over the strings and the property names of a JSON document: for filling placeholders, redacting and
// normalizing. It returns a copy and never changes the document.
internal static class JsonStrings
{
    // A copy of node with map applied to every string value and every property name. When two names of one object map to
    // one, clash gives the later one's name (it is called again while that name is taken) or throws.
    public static JsonNode? Map(JsonNode? node, Func<string, string> map, Func<JsonNameClash, string> clash)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(clash);
        return Map(node, map, clash, "$");
    }

    // " #2", " #3" for a name that is taken in its object.
    public static string Numbered(JsonNameClash clash)
    {
        return $"{clash.Mapped} #{clash.Occurrence}";
    }

    // The text of a string value, also of one that holds a CLR value written as a string, such as a Guid.
    public static bool TryGetString(JsonNode? node, out string text)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String)
        {
            text = value.TryGetValue<string>(out var direct) ? direct : JsonSerializer.Deserialize<string>(value.ToJsonString())!;
            return true;
        }

        text = string.Empty;
        return false;
    }

    private static JsonNode? Map(JsonNode? node, Func<string, string> map, Func<JsonNameClash, string> clash, string path)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject source:
            {
                var copy = new JsonObject();
                var originals = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (key, value) in source)
                {
                    var mapped = map(key);
                    if (originals.TryGetValue(mapped, out var first))
                    {
                        var occurrence = 2;
                        var name = clash(new JsonNameClash(path, first, key, mapped, occurrence));
                        while (copy.ContainsKey(name))
                        {
                            name = clash(new JsonNameClash(path, first, key, mapped, ++occurrence));
                        }

                        mapped = name;
                    }

                    originals.TryAdd(mapped, key);
                    copy[mapped] = Map(value, map, clash, ScenarioModelParser.Child(path, key));
                }

                return copy;
            }

            case JsonArray source:
            {
                var copy = new JsonArray();
                for (var index = 0; index < source.Count; index++)
                {
                    copy.Add(Map(source[index], map, clash, $"{path}[{index}]"));
                }

                return copy;
            }

            default:
                return TryGetString(node, out var text) ? JsonValue.Create(map(text)) : node.DeepClone();
        }
    }
}
