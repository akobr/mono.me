using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Platform.Storyteller.ChangeEvents;

// The JSON of the events a delivery sends: the names of ChangeCloudEvent's attributes, enums as strings and no nulls, as
// the API writes them for the watch, so a webhook receives the same event the watch returns.
public static class ChangeEventDeliveryJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    // A webhook's body: the page as a JSON array (application/cloudevents-batch+json).
    public static byte[] SerializeBatch(IReadOnlyList<ChangeCloudEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        return JsonSerializer.SerializeToUtf8Bytes(events, Options);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() },
        };

        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
