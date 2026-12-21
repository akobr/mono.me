using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// The canonical JSON of a value, for its hash: the keys of every object in ordinal order, arrays in their order, no
// whitespace, a number as the file writes it, and every string and key written again by one encoder (Utf8JsonWriter's
// default), so "é" and "\u00e9" are one text. The order of the keys, the layout and the comments of a file therefore do
// not change the hash, and every value does.
internal static class CanonicalJson
{
    // "sha256:" and the lower-case hex digits of the value's canonical JSON in UTF-8.
    public static string HashOf(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer, value);
        }

        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            default:
                // A number keeps its text (1.0 is not 1); true, false and null are their one text anyway.
                writer.WriteRawValue(value.GetRawText(), skipInputValidation: true);
                break;
        }
    }
}
