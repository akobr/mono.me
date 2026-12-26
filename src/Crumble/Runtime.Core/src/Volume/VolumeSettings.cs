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
    public JsonSerializerOptions SerializerOptions { get; set; } = new(JsonSerializerDefaults.Web);
}
