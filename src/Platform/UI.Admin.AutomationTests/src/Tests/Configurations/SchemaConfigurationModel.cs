using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// A responsibility, its annotation schema and the document that the test enters, in the form or as JSON: the model of
// ConfigurationSchemaFormTests.Configurations_SchemaForm_SavesValue, Configurations_SchemaViolation_SaveAnywayStoresIt and
// Configurations_FormListsAndMaps_SaveNestedValues in ConfigurationSchemaFormTests.json.
public sealed record SchemaConfigurationModel(string Annotation, JsonObject Schema, JsonObject Document);
