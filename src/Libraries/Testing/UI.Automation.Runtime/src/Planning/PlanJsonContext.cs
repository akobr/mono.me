using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Planning;

[JsonSerializable(typeof(RunPlan))]
internal sealed partial class PlanJsonContext : JsonSerializerContext
{
    // The options of plan.json: camelCase names, indented with LF on every system, a null member left out, and ids and
    // type names (+, <, quotes) written as they are; a missing member or a null where none is allowed refuses the file.
    // The reader matches the names as the writer writes them, as RunPlanFile does with schema, so "Suite" is an unknown
    // member. Built in code, because JsonSourceGenerationOptions has no encoder.
    public static PlanJsonContext Instance { get; } = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    });
}
