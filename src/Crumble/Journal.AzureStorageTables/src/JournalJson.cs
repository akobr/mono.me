using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>How the journal writes JSON. That it loses nothing without a sign is the matter of <see cref="CompleteJson"/>.</summary>
internal static class JournalJson
{
    public static JsonSerializerOptions CreateOptions() => new(JsonSerializerDefaults.Web)
    {
        // without them a tuple is an empty object
        IncludeFields = true,

        // a number that is not one, such as an average of nothing, must not cost the whole output
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,

        // set, not left out, so that an application can put the resolver of its JsonSerializerContext before it
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    /// <summary>Gets the options to store a value.</summary>
    public static JsonSerializerOptions CreateWriteOptions(JsonSerializerOptions options)
    {
        return CompleteJson.CreateWriteOptions(options, $"{nameof(TableJournalSettings)}.{nameof(TableJournalSettings.SerializerOptions)}");
    }
}
