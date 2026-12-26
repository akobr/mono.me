using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Platform.Storyteller.Api.Json;

// A value of such an enum in a body is one name, in any case, or an integer, also in a string. JsonStringEnumConverter
// reads names joined by commas as their values ORed, although the enum is no [Flags] enum: "AnnotationWrite,
// ConfigurationRead" is 1 | 2, ConfigurationWrite, a machine scope nobody asked for, and "Certificate, Federated" is
// Federated alone. Such a string is no value here; every other value is read and written by JsonStringEnumConverter, so
// an undefined integer still reaches the handler.
public sealed class SingleNameEnumJsonConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private static readonly JsonConverter<TEnum> EnumConverter =
        (JsonConverter<TEnum>)new JsonStringEnumConverter<TEnum>().CreateConverter(typeof(TEnum), JsonSerializerOptions.Default);

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // Without a message, as the enum converter fails a value: the serializer adds the path, $.Scopes[0].
        if (reader.TokenType == JsonTokenType.String && reader.GetString()!.Contains(','))
        {
            throw new JsonException();
        }

        return EnumConverter.Read(ref reader, typeToConvert, options);
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        EnumConverter.Write(writer, value, options);
    }
}
