using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Crumble;

/// <summary>
/// Writes a value that is declared as <see cref="object"/>, such as a property of the context, with the name of its type, so
/// that it comes back as what it was. Only simple values can do that, and another one is refused.
/// </summary>
internal sealed class ScalarConverter : JsonConverter<object>
{
    private const string TypeName = "type";
    private const string ValueName = "value";

    private static readonly FrozenDictionary<string, Type> Types = new[]
    {
        typeof(string), typeof(bool), typeof(char),
        typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(Int128), typeof(UInt128), typeof(Half), typeof(float), typeof(double), typeof(decimal),
        typeof(Guid), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan),
    }.ToFrozenDictionary(static type => type.Name, StringComparer.Ordinal);

    public static bool IsScalar(Type type) => Types.TryGetValue(type.Name, out var scalar) && scalar == type;

    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var json = JsonElement.ParseValue(ref reader);

        return Types.TryGetValue(json.GetProperty(TypeName).GetString()!, out var type)
            ? json.GetProperty(ValueName).Deserialize(type, options)
            : throw new JsonException($"The type '{json.GetProperty(TypeName)}' is not a simple one.");
    }

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        var type = value.GetType();

        if (!IsScalar(type))
        {
            throw new NotSupportedException(
                $"A value of the type {type} is declared as an object, and a job of TickerQ cannot keep its type. Only a string, a bool, a number, a Guid, a date and a time can be declared so.");
        }

        writer.WriteStartObject();
        writer.WriteString(TypeName, type.Name);
        writer.WritePropertyName(ValueName);
        JsonSerializer.Serialize(writer, value, type, options);
        writer.WriteEndObject();
    }
}
