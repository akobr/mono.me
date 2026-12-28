using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationNavigationTests.Configurations_List_ShowsVersionAndOpensDetail in
// ConfigurationNavigationTests.json: the responsibility, the filter that lists only it, and the document the test stores as
// its version 2.
public sealed record ListedConfigurationModel(string Annotation, string Filter, JsonObject Document);
