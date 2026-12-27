using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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
    /// Gets the options of the application without what loses a part of a value when it is written and hides it when it is
    /// read. The changes come last, because a modifier of one resolver does not see the types that a resolver before it knows.
    /// </summary>
    public static JsonSerializerOptions CreateReadOptions(JsonSerializerOptions options) => new(options)
    {
        // a member that is left out comes back with the default of the model, which can be another value
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,

        // a key is data, such as the number of an order
        DictionaryKeyPolicy = null,

        TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(WriteNullsAndZeros),
    };

    /// <summary>Gets the options to store a value: the ones to read it, with the check for derived objects.</summary>
    public static JsonSerializerOptions CreateWriteOptions(JsonSerializerOptions options)
    {
        var complete = CreateReadOptions(options);
        complete.TypeInfoResolver = complete.TypeInfoResolver!.WithAddedModifier(RefuseDerivedObjects);
        return complete;
    }

    /// <summary>
    /// Whether a value that was read has everything of the JSON <paramref name="stored"/>. It can have more: a model can have
    /// got new members since.
    /// </summary>
    /// <param name="stored">The JSON that was read.</param>
    /// <param name="value">The value of it.</param>
    /// <param name="options">The ones of <see cref="CreateReadOptions"/>.</param>
    public static bool IsComplete<TValue>(JsonElement stored, [DisallowNull] TValue value, JsonSerializerOptions options)
    {
        var read = Write(value);

        // Some sets have another order in each process, such as an immutable one of texts. That is no loss, but a stack that
        // is turned around is. It is so at each reading, and a set has the same order again, if its items have Equals().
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
                || (!isOrdered && Sort(stored).Zip(Sort(read)).All(static pair => IsContained(pair.First, pair.Second, isOrdered: false))));

        static IEnumerable<JsonElement> Sort(JsonElement items) =>
            items.EnumerateArray().OrderBy(static item => item.GetRawText(), StringComparer.Ordinal);
    }

    /// <summary>Writes a <see langword="null"/> or a zero also when an attribute of its property leaves it out.</summary>
    private static void WriteNullsAndZeros(JsonTypeInfo declared)
    {
        foreach (var property in declared.Properties)
        {
            var isLeftOut = property.AttributeProvider?
                .GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true)
                .Any(static attribute => attribute is JsonIgnoreAttribute { Condition: JsonIgnoreCondition.WhenWritingNull or JsonIgnoreCondition.WhenWritingDefault });

            if (isLeftOut == true && property.ShouldSerialize is { } shouldSerialize)
            {
                // the application can have a condition of its own there, for example to keep a secret out
                var type = property.PropertyType;

                // not a new one: a struct can have a constructor that gives it other values
                var zero = type.IsValueType && Nullable.GetUnderlyingType(type) is null ? RuntimeHelpers.GetUninitializedObject(type) : null;
                property.ShouldSerialize = (owner, value) => Equals(value, zero) || shouldSerialize(owner, value);
            }
        }
    }

    /// <summary>
    /// The serializer writes an item of a list or a property as the declared type, without what a derived class adds. Orleans
    /// carries the whole object, so nobody would notice that the journal has only a part of it.
    /// </summary>
    private static void RefuseDerivedObjects(JsonTypeInfo declared)
    {
        if (declared.Kind != JsonTypeInfoKind.Object || declared.Type.IsSealed)
        {
            return;
        }

        if (declared.PolymorphismOptions is { } polymorphism)
        {
            declared.PolymorphismOptions = GetRecognized(declared.Type, polymorphism);
        }

        if (declared.PolymorphismOptions is not null)
        {
            // the serializer itself refuses a type that is not listed
            return;
        }

        var onSerializing = declared.OnSerializing;
        declared.OnSerializing = value =>
        {
            if (value.GetType() != declared.Type)
            {
                throw new NotSupportedException(
                    $"An object of the type {value.GetType()} is declared as {declared.Type}, so its JSON would miss what the type adds. "
                    + $"Put [JsonDerivedType(typeof({value.GetType().Name}), \"a name\")] on {declared.Type}, or add a converter to {nameof(TableJournalSettings)}.{nameof(TableJournalSettings.SerializerOptions)}.");
            }

            onSerializing?.Invoke(value);
        };
    }

    /// <summary>Keeps only the derived types whose name is in the JSON. Without it nobody can tell which type an object had.</summary>
    /// <returns>The options without a fallback to the base type, or <see langword="null"/> when no derived type is left.</returns>
    private static JsonPolymorphismOptions? GetRecognized(Type declared, JsonPolymorphismOptions options)
    {
        var recognized = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = options.TypeDiscriminatorPropertyName,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
        };

        foreach (var derived in options.DerivedTypes)
        {
            if (derived.TypeDiscriminator is not null || derived.DerivedType == declared)
            {
                recognized.DerivedTypes.Add(derived);
            }
        }

        return recognized.DerivedTypes.Count > 0 ? recognized : null;
    }
}
