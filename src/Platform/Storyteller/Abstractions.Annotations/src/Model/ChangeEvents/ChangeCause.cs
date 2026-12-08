using System.Text.Json.Serialization;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// Why a key is in a change: it lives here, beside the event model, because the events carry it. New values go to the
// end: the stored records keep their names.
[Newtonsoft.Json.JsonConverter(typeof(StringEnumConverter))]
[System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<ChangeCause>))]
public enum ChangeCause
{
    // The key the write addressed.
    Direct = 0,

    // Created or restored because a descendant needed it.
    Ancestor,

    // Deleted, restored or purged together with its root.
    Cascade,

    // A configuration whose ancestor or template changed: its effective document may have changed.
    Inherited,
}
