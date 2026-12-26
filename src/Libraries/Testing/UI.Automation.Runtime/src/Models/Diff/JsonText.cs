using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A value of an output model as one line of text: a string as it is, anything else as the compact JSON that JavaScript
// writes (JSON.stringify), so the report and the recording player compare and show the same lines: <rst> and not
// \u003Crst\u003E, 1.5 for 1.50.
internal static class JsonText
{
    // The powers of ten that JavaScript writes without an exponent: 0.000001 to 100000000000000000000.
    private const int LeastPlainExponent = -6;
    private const int MostPlainExponent = 20;

    public static string LineOf(JsonNode? node)
    {
        if (JsonStrings.TryGetString(node, out var text))
        {
            return text;
        }

        return JsonOf(node);
    }

    // The value as JSON, a string in its quotes.
    public static string JsonOf(JsonNode? node)
    {
        var line = new StringBuilder();
        Append(line, node);
        return line.ToString();
    }

    // The names of an object in the order of JavaScript: those that are the index of an array first, by their number.
    public static IReadOnlyList<string> NamesOf(JsonObject value)
    {
        var names = value.Select(pair => pair.Key).ToList();
        return names.Exists(IsIndex)
            ? [.. names.Where(IsIndex).OrderBy(name => uint.Parse(name, CultureInfo.InvariantCulture)), .. names.Where(name => !IsIndex(name))]
            : names;
    }

    private static bool IsIndex(string name)
    {
        return uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && index < uint.MaxValue
            && string.Equals(index.ToString(CultureInfo.InvariantCulture), name, StringComparison.Ordinal);
    }

    private static void Append(StringBuilder line, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject value:
                line.Append('{');
                foreach (var (index, name) in NamesOf(value).Index())
                {
                    line.Append(index == 0 ? string.Empty : ",");
                    AppendString(line, name);
                    line.Append(':');
                    Append(line, value[name]);
                }

                line.Append('}');
                break;
            case JsonArray items:
                line.Append('[');
                foreach (var (index, item) in items.Index())
                {
                    line.Append(index == 0 ? string.Empty : ",");
                    Append(line, item);
                }

                line.Append(']');
                break;
            default:
                if (JsonStrings.TryGetString(node, out var text))
                {
                    AppendString(line, text);
                }
                else
                {
                    line.Append(node?.GetValueKind() == JsonValueKind.Number ? NumberOf(node) : node?.ToJsonString() ?? "null");
                }

                break;
        }
    }

    private static void AppendString(StringBuilder line, string text)
    {
        line.Append('"');
        foreach (var character in text)
        {
            switch (character)
            {
                case '"' or '\\':
                    line.Append('\\').Append(character);
                    break;
                case '\b':
                    line.Append("\\b");
                    break;
                case '\f':
                    line.Append("\\f");
                    break;
                case '\n':
                    line.Append("\\n");
                    break;
                case '\r':
                    line.Append("\\r");
                    break;
                case '\t':
                    line.Append("\\t");
                    break;
                case < ' ':
                    line.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:x4}");
                    break;
                default:
                    line.Append(character);
                    break;
            }
        }

        line.Append('"');
    }

    // The shortest text that gives the same double again, as .NET and JavaScript both write it, but with an exponent only
    // where JavaScript has one.
    private static string NumberOf(JsonNode node)
    {
        var number = double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);
        if (!double.IsFinite(number))
        {
            return "null";
        }

        if (number == 0)
        {
            return "0";
        }

        var text = number.ToString("R", CultureInfo.InvariantCulture);
        var at = text.IndexOf('E', StringComparison.Ordinal);
        if (at < 0)
        {
            return text;
        }

        var exponent = int.Parse(text.AsSpan(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var sign = number < 0 ? "-" : string.Empty;
        var digits = text[sign.Length..at].Replace(".", string.Empty, StringComparison.Ordinal);
        if (exponent is < LeastPlainExponent or > MostPlainExponent)
        {
            var fraction = digits.Length > 1 ? $".{digits[1..]}" : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{sign}{digits[0]}{fraction}e{(exponent < 0 ? "-" : "+")}{Math.Abs(exponent)}");
        }

        if (exponent < 0)
        {
            return $"{sign}0.{new string('0', -exponent - 1)}{digits}";
        }

        return digits.Length > exponent + 1
            ? $"{sign}{digits[..(exponent + 1)]}.{digits[(exponent + 1)..]}"
            : sign + digits.PadRight(exponent + 1, '0');
    }
}
