using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_FormPreview_RendersObjectSchema in ModelingSchemaTests.json: the
// responsibility the test creates; the object schema, whose property ticket is the field of the form preview by its
// title; the value the test fills into that field; and a schema that has no preview.
public sealed record SchemaPreviewModel(string Annotation, JsonObject Schema, string Ticket, JsonObject WithoutPreview);
