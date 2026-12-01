using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Shared;

// Times are UTC in ISO 8601 with Z, whatever offset the value has: 2026-12-01T10:00:03Z, and with milliseconds when
// there are some, 2026-12-01T10:00:03.250Z. These are the two forms that every JavaScript engine must parse; the
// serializer's own text has an offset (+00:00) and up to seven digits.
internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Seconds = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string Milliseconds = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.GetDateTimeOffset();
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        var utc = value.UtcDateTime;
        writer.WriteStringValue(utc.ToString(utc.Millisecond == 0 ? Seconds : Milliseconds, CultureInfo.InvariantCulture));
    }
}
