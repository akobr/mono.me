using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_InvalidDocument_BlocksSaveUntilFixed in ModelingSchemaTests.json: the
// responsibility the test creates; a document that breaks the meta-schema; the text of a document that does not parse;
// the valid schema, whose property limit has a maximum; and the change of that maximum, which the test reverts.
public sealed record InvalidSchemasModel(string Annotation, JsonObject UnknownType, string SyntaxError, JsonObject Valid, TextChange Change)
{
    public TextChange Change { get; } = ModelValue.Require(
        Change,
        Change.From == Valid["properties"]?["limit"]?["maximum"]?.ToJsonString(),
        "must change properties.limit.maximum of valid, which the test expects back after Revert");
}
