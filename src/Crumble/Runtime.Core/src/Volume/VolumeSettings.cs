using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Crumble;

/// <summary>The settings of volumes, the same for every store.</summary>
public class VolumeSettings
{
    /// <summary>
    /// Gets or sets how models are read and written. By default the names are in camel case, and reading ignores the case.
    /// With the options of a <see cref="JsonSerializerContext"/> models need no reflection.
    /// </summary>
    /// <remarks>
    /// Other options replace the defaults. A context keeps the names with
    /// <c>[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]</c>. Without it, stored models are read with empty
    /// properties, and without an error.
    /// </remarks>
    public JsonSerializerOptions SerializerOptions { get; set; } = new(JsonSerializerDefaults.Web);
}
