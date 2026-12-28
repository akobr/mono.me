using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationBindingTests.Configurations_JsonEditor_CompletesAndExplainsBindings in
// ConfigurationBindingTests.json: the responsibility, the document whose one path the completion offers, the property whose
// value the test types, the start of the binding, and two filters of the binding reference, one that finds config and one
// that finds nothing.
public sealed record BindingCompletionModel(string Annotation, JsonObject Document, string Property, string Typed, string Filter, string NoMatch);
