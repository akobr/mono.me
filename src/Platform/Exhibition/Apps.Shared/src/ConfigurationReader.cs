using System.Globalization;
using System.Text.Json;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared;

// Tolerant typed reads of a resolved document by a path of member names in dots ("crm.tickets.prefix"). A member that
// is missing, null or of another type reads as nothing, and so does a string that starts with '@': a binding that the
// platform left as text, as a secret is for a machine without the right to read it. Nothing here throws on a document,
// so an application never does.
public sealed class ConfigurationReader
{
    private const char BindingStart = '@';

    private readonly JObject? _document;

    // Without a document every read is nothing.
    public ConfigurationReader(JObject? document)
    {
        _document = document;
    }

    // A reader of no document, for a configuration that could not be read.
    public static ConfigurationReader Empty { get; } = new(null);

    // Whether the member exists with a value: an object or an array too, but not null and not a binding left as text.
    public bool Has(string path)
    {
        return Find(path) is { } token && !IsNothing(token);
    }

    public string? String(string path)
    {
        return Find(path) is JValue { Type: JTokenType.String, Value: string text } && !IsBinding(text) ? text : null;
    }

    public string String(string path, string fallback)
    {
        return String(path) ?? fallback;
    }

    // A whole number in the range of an int. A math binding answers a decimal, so 27.0 is 27; 27.5 is nothing.
    public int? Int(string path)
    {
        return Long(path) is { } number and >= int.MinValue and <= int.MaxValue ? (int)number : null;
    }

    public int Int(string path, int fallback)
    {
        return Int(path) ?? fallback;
    }

    public long? Long(string path)
    {
        return Find(path) is JValue value ? ToWhole(value) : null;
    }

    public long Long(string path, long fallback)
    {
        return Long(path) ?? fallback;
    }

    public double? Number(string path)
    {
        return Find(path) is JValue { Type: JTokenType.Integer or JTokenType.Float } value && ToDouble(value) is { } number && double.IsFinite(number)
            ? number
            : null;
    }

    public double Number(string path, double fallback)
    {
        return Number(path) ?? fallback;
    }

    public bool? Bool(string path)
    {
        return Find(path) is JValue { Type: JTokenType.Boolean, Value: bool flag } ? flag : null;
    }

    public bool Bool(string path, bool fallback)
    {
        return Bool(path) ?? fallback;
    }

    // An array of strings, as a whole: one item of another type, or a binding left as text, makes it nothing.
    public IReadOnlyList<string>? Strings(string path)
    {
        if (Find(path) is not JArray array)
        {
            return null;
        }

        var items = new List<string>(array.Count);

        foreach (var item in array)
        {
            if (item is not JValue { Type: JTokenType.String, Value: string text } || IsBinding(text))
            {
                return null;
            }

            items.Add(text);
        }

        return items.AsReadOnly();
    }

    public IReadOnlyList<string> Strings(string path, IReadOnlyList<string> fallback)
    {
        return Strings(path) ?? fallback;
    }

    // An object or an array as the JSON it is, for a setting that an application shows without reading into it.
    public JsonElement? Json(string path)
    {
        if (Find(path) is not { Type: JTokenType.Object or JTokenType.Array } token)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(token.ToString(Newtonsoft.Json.Formatting.None));
            return document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // A token that does not write as JSON: nothing, as for any other member that cannot be read.
            return null;
        }
    }

    private static bool IsNothing(JToken token)
    {
        return token.Type is JTokenType.Null or JTokenType.Undefined
            || (token is JValue { Type: JTokenType.String, Value: string text } && IsBinding(text));
    }

    private static bool IsBinding(string text)
    {
        return text.Length > 0 && text[0] == BindingStart;
    }

    private static long? ToWhole(JValue value)
    {
        try
        {
            switch (value.Type)
            {
                case JTokenType.Integer:
                    return Convert.ToInt64(value.Value, CultureInfo.InvariantCulture);

                case JTokenType.Float:
                {
                    var number = Convert.ToDecimal(value.Value, CultureInfo.InvariantCulture);
                    return number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue ? (long)number : null;
                }

                default:
                    return null;
            }
        }
        catch (Exception exception) when (exception is OverflowException or InvalidCastException or FormatException)
        {
            // A number beyond 64 bits, or a float that is not a number (NaN).
            return null;
        }
    }

    private static double? ToDouble(JValue value)
    {
        try
        {
            return Convert.ToDouble(value.Value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is OverflowException or InvalidCastException or FormatException)
        {
            return null;
        }
    }

    // The member at the path, by exact names; null when a step of the path is missing or is no object.
    private JToken? Find(string path)
    {
        if (_document is null || string.IsNullOrEmpty(path))
        {
            return null;
        }

        JToken current = _document;

        foreach (var name in path.Split('.'))
        {
            if (current is not JObject parent || parent.Property(name, StringComparison.Ordinal) is not { } property)
            {
                return null;
            }

            current = property.Value;
        }

        return current;
    }
}
