using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>
/// Writes the inputs and outputs of crumbs as JSON and reads them, so that a crumb and its caller never share an object. What
/// JSON cannot carry as it is, is a failure when it is written, never a part that is missing in the copy.
/// </summary>
internal sealed class CrumbValues
{
    private const string Setting = $"{nameof(TickerQCrumbSettings)}.{nameof(TickerQCrumbSettings.SerializerOptions)}";

    private readonly JsonSerializerOptions _readOptions;
    private readonly JsonSerializerOptions _writeOptions;

    public CrumbValues(JsonSerializerOptions options)
    {
        var complete = new JsonSerializerOptions(options);
        complete.Converters.Add(new ScalarConverter()); // the last one, so a converter of the application for an object comes first
        complete.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
            .WithAddedModifier(CarriedMembers.Carry);

        _readOptions = CompleteJson.CreateReadOptions(complete);
        _writeOptions = CompleteJson.CreateWriteOptions(complete, Setting);
        _writeOptions.TypeInfoResolver = _writeOptions.TypeInfoResolver!
            .WithAddedModifier(CollectionCheck.Add)
            .WithAddedModifier(RefuseStringBuilder);
    }

    /// <summary>Writes a value, and reads it again to be sure that nothing of it is lost.</summary>
    /// <param name="value">The input or output of a crumb.</param>
    /// <param name="declared">The type that the crumb declares for it.</param>
    /// <param name="description">What the value is, for the text of a failure.</param>
    /// <returns>The JSON, the type that it has to be read as, and a copy of the value.</returns>
    /// <exception cref="NotSupportedException">JSON cannot carry the value.</exception>
    public (JsonElement Json, Type Type, object Copy) Write(object value, Type declared, string description)
    {
        try
        {
            var type = GetTypeToWrite(value, declared);
            var json = JsonSerializer.SerializeToElement(value, type, _writeOptions);

            if (ScalarConverter.IsScalar(type))
            {
                return (json, type, value);
            }

            var copy = json.Deserialize(type, _readOptions);

            return copy is not null && CompleteJson.IsComplete(json, copy, type, type, _readOptions)
                ? (json, type, copy)
                : throw new NotSupportedException($"A {type} that was read from its JSON is not the same as before, so a part of it would be lost. Each member needs a setter or a parameter of the constructor.");
        }
        catch (Exception exception)
        {
            throw new NotSupportedException($"The {description} cannot be carried by a job of TickerQ. {exception.Message} A converter in {Setting} can help.", exception);
        }
    }

    public object? Read(JsonElement json, Type type) => json.Deserialize(type, _readOptions);

    /// <summary>The copy would have the same JSON, because that is only the length, and zeros instead of the text.</summary>
    private static void RefuseStringBuilder(JsonTypeInfo declared)
    {
        if (declared.Type == typeof(StringBuilder) && declared.Kind == JsonTypeInfoKind.Object)
        {
            declared.OnSerializing = static _ => throw new NotSupportedException($"The JSON of a {typeof(StringBuilder)} has its length, but not its text. Use a string.");
        }
    }

    /// <summary>
    /// A list or a class with a converter is written as the crumb declares it. Any other object is written as what it is, which
    /// can be a class that derives from the declared one.
    /// </summary>
    private Type GetTypeToWrite(object value, Type declared)
    {
        return declared == typeof(object) || _writeOptions.GetTypeInfo(declared).Kind == JsonTypeInfoKind.Object
            ? value.GetType()
            : declared;
    }
}
