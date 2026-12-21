using System.Text.Json.Nodes;

namespace _42.Platform.Cli.AutomationTests.Tests.Schemas;

// The two versions of the schema that SchemaRestoreTests.Schema_Restore writes: v1 requires a property that the
// configuration lacks, v2 does not.
public sealed record SchemaVersions(JsonObject V1, JsonObject V2);
