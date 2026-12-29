using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of the tests of ConfigurationConflictTests: the responsibility, its stored document, the document that this
// editor saves over it, and the values that another writer stores in between.
public sealed record ConfigurationConflictModel(string Annotation, JsonObject Stored, JsonObject Mine, JsonObject Theirs)
{
    public JsonObject Mine { get; } = ModelValue.Require(Mine, ModelValue.Differ(Mine, Stored), "must differ from stored");

    public JsonObject Theirs { get; } = ModelValue.Require(
        Theirs,
        ModelValue.Differ(Stored, Mine, Theirs),
        "must differ from stored and mine");
}
