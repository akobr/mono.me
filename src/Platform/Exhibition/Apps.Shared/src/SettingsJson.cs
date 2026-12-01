using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using _42.Platform.Exhibition.Shared;

namespace _42.Platform.Exhibition.Apps.Shared;

// The JSON of a tenant's settings and of an action's result: the JSON of the services, but a member without a value
// is left out. So a setting that does not apply to a tenant is absent, never null, and an application says "does not
// apply" with a null in its record.
internal static class SettingsJson
{
    // The effects of the scenarios name paths of the settings, and "status" for the status of the tenant itself.
    private const string ReservedPath = "status";

    public static JsonSerializerOptions Options { get; } = Create();

    // An object of the members that have a value. Null for a value that does not write as an object.
    public static JsonObject? ToObject<T>(T value)
    {
        return JsonSerializer.SerializeToNode(value, Options) as JsonObject;
    }

    // The settings of a tenant: the common ones first, then the application's own. A name of the application's that
    // is one of the common ones, or the reserved one, is a mistake of the application, and throws.
    public static JsonObject Merge<TSettings>(CommonSettings common, TSettings own)
    {
        var settings = ToObject(common)!;

        foreach (var (name, value) in ToObject(own) ?? new JsonObject())
        {
            if (string.Equals(name, ReservedPath, StringComparison.Ordinal))
            {
                throw new ArgumentException($"'{ReservedPath}' is the path of a tenant's status in the scenarios, so no setting of an application has that name.", nameof(own));
            }

            settings.Add(name, value?.DeepClone());
        }

        return settings;
    }

    // The choices of an application as GET /api/app answers them, written once: the members that have a value. Null
    // for an application without choices. Choices that do not write as an object are a mistake of the application,
    // and throw.
    public static JsonElement? ToChoices(string app, object? choices)
    {
        if (choices is null)
        {
            return null;
        }

        var json = JsonSerializer.SerializeToElement(choices, choices.GetType(), Options);

        return json.ValueKind == JsonValueKind.Object
            ? json
            : throw new ArgumentException($"The choices of the application '{app}' must be an object with a member per list.", nameof(choices));
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(ExhibitionJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
