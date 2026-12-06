using System.Text.Json.Serialization;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller.ChangeEvents;

// What a change entry is about. New values go to the end: the stored records keep their names.
[Newtonsoft.Json.JsonConverter(typeof(StringEnumConverter))]
[System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<ChangeKind>))]
public enum ChangeKind
{
    Annotation = 0,
    Configuration,
    KeyValue,
}
