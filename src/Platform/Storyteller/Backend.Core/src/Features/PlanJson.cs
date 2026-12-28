using System.Globalization;
using System.Text.Json;

namespace _42.Platform.Storyteller.Features;

// Reads the two documents of the plans. The names of the members ignore case, as everywhere in a configuration that .NET
// binds; a value of the wrong kind is a FormatException that names it. So is a member that is there twice, such as
// ExpiresAt and expiresAt: a write merges by the exact name and keeps both, and one of them would count silently.
internal static class PlanJson
{
    // path: where the parent is, or null for the document itself.
    public static bool TryGet(JsonElement parent, string name, string? path, out JsonElement value)
    {
        value = default;
        var isFound = false;

        if (parent.ValueKind == JsonValueKind.Object)
        {
            foreach (var member in parent.EnumerateObject())
            {
                if (!string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (isFound)
                {
                    throw GivenTwice(path is null ? name : $"{path}.{name}");
                }

                value = member.Value;
                isFound = true;
            }
        }

        return isFound && value.ValueKind != JsonValueKind.Null;
    }

    public static FormatException GivenTwice(string path)
    {
        return new FormatException($"{path} is given more than once: upper and lower case don't count.");
    }

    public static string? GetText(JsonElement parent, string name, string path)
    {
        if (!TryGet(parent, name, path, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : throw new FormatException($"{path}.{name} must be a text.");
    }

    public static bool? GetBoolean(JsonElement parent, string name, string path)
    {
        if (!TryGet(parent, name, path, out var value))
        {
            return null;
        }

        return value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new FormatException($"{path}.{name} must be true or false.");
    }

    // ISO 8601; without a time zone it is UTC.
    public static DateTimeOffset? GetTime(JsonElement parent, string name, string path)
    {
        if (GetText(parent, name, path) is not { } text)
        {
            return null;
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : throw new FormatException($"{path}.{name} must be a date and time, such as 2027-12-31T00:00:00Z.");
    }
}
