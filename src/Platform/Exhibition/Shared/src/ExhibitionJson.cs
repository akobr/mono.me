using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Shared;

// The JSON of every service of the exhibition, which the SPA is built against:
// - members are camelCase; the keys of a dictionary stay as they are, because they are data (a path of settings, a key);
// - an enum is its name, a PascalCase word, and is never read from a number;
// - a null member is written ("error": null). A member that must be absent instead carries
//   [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)], and settings that apply only to some tenants are
//   built as a dictionary or a JsonObject, which has only the members that were added;
// - a DateTimeOffset is written in UTC with Z (UtcDateTimeOffsetConverter);
// - a number is read only from a number: "5" is not 5.
public static class ExhibitionJson
{
    // What the services answer with: minimal APIs get the same settings through Apply.
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    // The same, for a file that people read and git compares: indented, with \n on every system.
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    // Sets every value, also the ones a new JsonSerializerOptions has by default: the options of minimal APIs start
    // from other defaults, and both must write the same text.
    public static void Apply(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.DictionaryKeyPolicy = null;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.NumberHandling = JsonNumberHandling.Strict;

        // An answer is JSON for a client that parses it, never text inside a page: quotes, & and non-ASCII letters stay
        // readable, as in the default of minimal APIs.
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.Converters.Add(new UtcDateTimeOffsetConverter());
    }

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions();
        Apply(options);

        if (indented)
        {
            options.WriteIndented = true;
            options.NewLine = "\n";
        }

        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
