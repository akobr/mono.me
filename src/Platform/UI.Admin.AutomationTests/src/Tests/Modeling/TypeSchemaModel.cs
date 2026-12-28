using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_CreateAndDeleteTypeSchema_UpdatesTypeRow in ModelingSchemaTests.json: the
// code of the type and the schema the test creates for it and deletes again. The type stays rst: the test looks for the
// labels of the responsibility ("Responsibility schema").
public sealed record TypeSchemaModel(string Type, JsonObject Schema);
