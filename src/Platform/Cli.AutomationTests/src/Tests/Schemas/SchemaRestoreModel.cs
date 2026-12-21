using System.Text.Json.Nodes;

namespace _42.Platform.Cli.AutomationTests.Tests.Schemas;

// A variant of SchemaRestoreTests.Schema_Restore in SchemaRestoreTests.json: the kind of schema it restores, the
// annotations it creates, the address of the schema after the command, the annotation whose configuration breaks
// version 1, the two versions of the schema and that configuration. The keys are <rst> and <unt>, which the test names
// before it fills the model.
public sealed record SchemaRestoreModel(SchemaKind Kind, string[] Annotations, string[] Address, string Configured, SchemaVersions Schemas, JsonObject Configuration);
