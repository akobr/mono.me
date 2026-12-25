using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The two versions of a schema that a test saves one after the other. They differ in the maximum of their property limit
// only, so their comparison has one change.
public sealed record SchemaVersions(JsonObject V1, JsonObject V2);
