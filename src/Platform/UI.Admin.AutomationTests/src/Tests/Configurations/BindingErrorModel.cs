using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationBindingTests.Configurations_Resolved_ShowsBindingError in ConfigurationBindingTests.json: the
// responsibility, the document whose binding the target cannot evaluate (the mock and a deployed server refuse different
// ones), and the document that replaces it.
public sealed record BindingErrorModel(string Annotation, JsonObject BrokenOnMock, JsonObject BrokenOnServer, JsonObject Fixed);
