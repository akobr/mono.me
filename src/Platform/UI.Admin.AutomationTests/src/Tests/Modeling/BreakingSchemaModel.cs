using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_BreakingChange_SaveAnywayForcesIt in ModelingSchemaTests.json: the
// responsibility the test creates, its own configuration, and the schema that this configuration breaks (retries over
// the maximum).
public sealed record BreakingSchemaModel(string Annotation, JsonObject Configuration, JsonObject Schema);
