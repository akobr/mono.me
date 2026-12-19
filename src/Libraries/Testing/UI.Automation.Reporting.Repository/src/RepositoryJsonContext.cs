using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// The options of the runtime's results.jsonl, so Reporting:ReplayFile reads a downloaded one too.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RepositoryResultsLine))]
internal sealed partial class RepositoryJsonContext : JsonSerializerContext
{
}
