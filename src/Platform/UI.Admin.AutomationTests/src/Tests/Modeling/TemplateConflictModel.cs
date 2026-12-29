using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingTemplateTests.Templates_ConcurrentChange_OpensConflictDialog in ModelingTemplateTests.json: the
// code of the type; the template the test saves first; the draft it changes it to, twice; and the two templates another
// writer saves in the meantime, one per conflict. Each is {"retries": <n>} with a number of its own.
public sealed record TemplateConflictModel(string Type, JsonObject Saved, JsonObject Draft, JsonObject[] Elsewhere)
{
    public JsonObject Draft { get; } = ModelValue.Require(Draft, ModelValue.Differ(Draft, Saved), "must differ from saved");

    public JsonObject[] Elsewhere { get; } = ModelValue.Require(
        Elsewhere,
        Elsewhere is [var first, var second] && ModelValue.Differ(Saved, Draft, first, second),
        "must be two templates, one per conflict, that differ from each other, from saved and from draft");
}
