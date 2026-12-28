using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_CreateAnnotationSchema_ListsVersionOne in ModelingSchemaTests.json: the
// responsibility the test creates and the schema it gives it.
public sealed record AnnotationSchemaModel(string Annotation, JsonObject Schema);
