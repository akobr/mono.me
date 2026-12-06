using System.Text.Json.Serialization;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller.ChangeEvents;

// Where the deliveries of a view's events go. New values go to the end: stored cursors and queued messages keep their
// names.
[Newtonsoft.Json.JsonConverter(typeof(StringEnumConverter))]
[System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<ChangeEventSink>))]
public enum ChangeEventSink
{
    Webhook = 0,
    EventGrid,
}
