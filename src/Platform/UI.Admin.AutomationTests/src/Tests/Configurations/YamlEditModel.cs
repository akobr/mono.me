using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationEditTests.Configurations_YamlMode_SavesAndKeepsFormat in ConfigurationEditTests.json: the
// responsibility, its stored document, and the one the test types over it as YAML (each of its members is a change).
public sealed record YamlEditModel(string Annotation, JsonObject Stored, JsonObject Edited);
