using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace _42.Platform.Exhibition.Shared;

// The JSON of every service of the exhibition, which the SPA is built against:
// - members are camelCase; the keys of a dictionary stay as they are, because they are data (a path of settings, a key);
// - an enum is its name, a PascalCase word, and is never read from a number;
// - a null member is written ("error": null). A member that must be absent instead carries
//   [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)], and settings that apply only to some tenants are
//   built as a dictionary or a JsonObject, which has only the members that were added;
// - a DateTimeOffset is written in UTC with Z (UtcDateTimeOffsetConverter);
// - a number is read only from a number: "5" is not 5;
// - a body is read as UTF-8 only (IsContentTypeOf).
public static class ExhibitionJson
{
    private const string Utf8 = "utf-8";

    // What the services answer with: minimal APIs get the same settings through Apply.
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    // The same, for a file that people read and git compares: indented, with \n on every system.
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    // Whether a request says that its body is JSON as the services read it: a JSON content type, in UTF-8 when it
    // names a charset. An endpoint that reads its body itself asks this first and answers 400 otherwise.
    //
    // Another charset is refused before the read, known to the runtime or not: ReadFromJsonAsync looks the charset up
    // and throws for a name it does not know, with the caller's text in the exception. That would be a 500 and a line
    // of the log for a caller's mistake.
    public static bool IsContentTypeOf(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.HasJsonContentType()
            && MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            && (!contentType.Charset.HasValue || contentType.Charset.Equals(Utf8, StringComparison.OrdinalIgnoreCase));
    }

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
