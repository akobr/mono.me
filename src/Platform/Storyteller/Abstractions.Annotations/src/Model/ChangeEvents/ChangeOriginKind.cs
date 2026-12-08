using System.Text.Json.Serialization;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// What caused an invalidation of inherited configurations. New values go to the end: the stored records keep their names.
[Newtonsoft.Json.JsonConverter(typeof(StringEnumConverter))]
[System.Text.Json.Serialization.JsonConverter(typeof(JsonStringEnumConverter<ChangeOriginKind>))]
public enum ChangeOriginKind
{
    // The configuration of an ancestor was written (Key).
    Configuration = 0,

    // The view's template of a type was written (TypeCode).
    Template,
}
