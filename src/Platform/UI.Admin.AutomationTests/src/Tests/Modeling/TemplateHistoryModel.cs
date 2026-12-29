using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingTemplateTests.Templates_CreateEditAndDelete_KeepsVersions in ModelingTemplateTests.json: the
// code of the type and the two versions of its template, which differ in the value of retries only, so their comparison
// has one change. The type stays rst: the test looks for the labels of the responsibility ("Responsibility template").
public sealed record TemplateHistoryModel(string Type, JsonObject V1, JsonObject V2)
{
    public JsonObject V2 { get; } = ModelValue.Require(V2, ModelValue.Differ(V1, V2), "must differ from v1");
}
