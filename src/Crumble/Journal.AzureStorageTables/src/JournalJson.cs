using System.Diagnostics.CodeAnalysis;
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
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    /// <summary>
    /// Gets the options of the application with the check for derived objects. It is added last, because a modifier of one
    /// resolver does not see the types that a resolver before it knows.
    /// </summary>
    public static JsonSerializerOptions CreateWriteOptions(JsonSerializerOptions options) => new(options)
    {
        TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(RefuseDerivedObjects),
    };

    /// <summary>
    /// Whether a value that was read has everything of the JSON <paramref name="stored"/>. It can have more: a model can have
    /// got new members since.
    /// </summary>
    public static bool IsComplete<TValue>(JsonElement stored, [DisallowNull] TValue value, JsonSerializerOptions options)
    {
        var read = Write(value);

        // Some sets have another order in each process, such as an immutable one of texts. That is no loss, but a stack that
        // is turned around is. It is so at each reading, and a set has the same order again.
        return IsContained(stored, read, isOrdered: true)
            || (IsContained(stored, read, isOrdered: false) && JsonElement.DeepEquals(read, Write(read.Deserialize<TValue>(options)!)));

        JsonElement Write(object something) => JsonSerializer.SerializeToElement(something, something.GetType(), options);
    }

    private static bool IsContained(JsonElement stored, JsonElement read, bool isOrdered) => (stored.ValueKind, read.ValueKind) switch
    {
        (JsonValueKind.Object, JsonValueKind.Object) => HasMembers(stored, read, isOrdered),
        (JsonValueKind.Array, JsonValueKind.Array) => HasItems(stored, read, isOrdered),

        // a local time has the offset of the host that writes it
        (JsonValueKind.String, JsonValueKind.String) when stored.TryGetDateTimeOffset(out var time) && read.TryGetDateTimeOffset(out var other) => time == other,
        _ => JsonElement.DeepEquals(stored, read),
    };

    private static bool HasMembers(JsonElement stored, JsonElement read, bool isOrdered)
    {
        // not TryGetProperty(), which searches the whole object each time: a dictionary can have many members
        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        foreach (var member in read.EnumerateObject())
        {
            members[member.Name] = member.Value;
        }

        return stored.EnumerateObject().All(member => members.TryGetValue(member.Name, out var other)
            ? IsContained(member.Value, other, isOrdered)
            : member.Value.ValueKind == JsonValueKind.Null);
    }

    private static bool HasItems(JsonElement stored, JsonElement read, bool isOrdered)
    {
        return stored.GetArrayLength() == read.GetArrayLength()
            && (stored.EnumerateArray().Zip(read.EnumerateArray()).All(pair => IsContained(pair.First, pair.Second, isOrdered))
                || (!isOrdered && Sort(stored).SequenceEqual(Sort(read), StringComparer.Ordinal)));

        static IEnumerable<string> Sort(JsonElement items) =>
            items.EnumerateArray().Select(static item => item.GetRawText()).Order(StringComparer.Ordinal);
    }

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
