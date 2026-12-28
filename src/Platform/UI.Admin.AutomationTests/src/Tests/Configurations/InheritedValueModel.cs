using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationSchemaFormTests.Configurations_InheritedValue_OverrideAndReset in
// ConfigurationSchemaFormTests.json: the responsibility with the document that its unit inherits, the unit, and the unit's
// schema.
public sealed record InheritedValueModel(ConfigurationModel Responsibility, string Unit, JsonObject Schema);
