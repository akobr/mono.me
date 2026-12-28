using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationEditTests.Configurations_Versions_CompareShowsDiff in ConfigurationEditTests.json: the
// responsibility and the documents of its versions 2 and 3, which differ in one line. Version 1 is the empty document of
// "Create empty".
public sealed record ConfigurationVersionsModel(string Annotation, JsonObject V2, JsonObject V3);
