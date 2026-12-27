using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>The JSON of inputs and outputs. It must not lose a part of them without a sign.</summary>
internal static class JournalJson
{
    public static JsonSerializerOptions CreateOptions() => new(JsonSerializerDefaults.Web)
    {
        // without them a tuple is an empty object
        IncludeFields = true,

        // a number that is not one, such as an average of nothing, must not cost the whole output
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,

        // set, not left out, so that an application can put the resolver of its JsonSerializerContext before it
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RefuseDerivedObjects } },
    };

    /// <summary>Whether everything in the JSON <paramref name="stored"/> is also in <paramref name="read"/>, which can have more.</summary>
    public static bool IsContained(JsonElement stored, JsonElement read) => (stored.ValueKind, read.ValueKind) switch
    {
        (JsonValueKind.Object, JsonValueKind.Object) => stored
            .EnumerateObject()
            .All(member => read.TryGetProperty(member.Name, out var other)
                ? IsContained(member.Value, other)
                : member.Value.ValueKind == JsonValueKind.Null),
        (JsonValueKind.Array, JsonValueKind.Array) => stored.GetArrayLength() == read.GetArrayLength()
            && stored.EnumerateArray().Zip(read.EnumerateArray()).All(static pair => IsContained(pair.First, pair.Second)),
        _ => JsonElement.DeepEquals(stored, read),
    };

    /// <summary>
    /// The serializer writes an item of a list or a property as the declared type, without what a derived class adds. Orleans
    /// carries the whole object, so nobody would notice that the journal has only a part of it.
    /// </summary>
    private static void RefuseDerivedObjects(JsonTypeInfo declared)
    {
        // with polymorphism options the serializer knows the derived types, or refuses the object itself
        if (declared.Kind != JsonTypeInfoKind.Object || declared.Type.IsSealed || declared.PolymorphismOptions is not null)
        {
            return;
        }

        var onSerializing = declared.OnSerializing;
        declared.OnSerializing = value =>
        {
            if (value.GetType() != declared.Type)
            {
                throw new NotSupportedException(
                    $"An object of the type {value.GetType()} is declared as {declared.Type}, so its JSON would miss what the type adds. "
                    + $"Put the attributes [JsonPolymorphic] and [JsonDerivedType] on {declared.Type}, or add a converter to {nameof(TableJournalSettings)}.{nameof(TableJournalSettings.SerializerOptions)}.");
            }

            onSerializing?.Invoke(value);
        };
    }
}
