using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationBindingTests.Configurations_FormBinding_UseAndConvertToValue in ConfigurationBindingTests.json:
// the responsibility and its schema, whose text field becomes a binding.
public sealed record BindingFormModel(string Annotation, JsonObject Schema);
