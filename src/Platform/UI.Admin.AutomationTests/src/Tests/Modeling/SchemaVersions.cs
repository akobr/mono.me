using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The two versions of a schema that a test saves one after the other. They differ in the maximum of their property limit
// only, so their comparison has one change.
public sealed record SchemaVersions(JsonObject V1, JsonObject V2)
{
    public JsonObject V2 { get; } = ModelValue.Require(V2, ModelValue.Differ(Maximum(V1), Maximum(V2)), "must have another properties.limit.maximum than v1");

    private static JsonNode? Maximum(JsonObject schema)
    {
        return schema["properties"]?["limit"]?["maximum"];
    }
}
