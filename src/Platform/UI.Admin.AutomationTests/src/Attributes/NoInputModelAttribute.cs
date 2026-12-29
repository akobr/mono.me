// In the root namespace like AreaAttribute, so a test writes [NoInputModel("…")] without a using.
namespace _42.Platform.UI.Admin.AutomationTests;

// A test of a case that has no input model, because it creates, enters and generates nothing, and picks nothing as its
// parameter (choices that it only walks through, such as the presets of a dialog, are none): the written exception from
// the rule that every test of a case takes its data from <Class>.json. The reason is one sentence that names what the test
// does, e.g. "It only opens three old addresses of the project and looks at the sections they lead to."
// Read only by the checks: ScenarioModelsCheck refuses it on a test that takes data, and CaseListCheck holds the list of
// test-cases.md to it. It changes nothing in the run, and the recordings do not depend on it (SourceDeclarations.Counts).
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoInputModelAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
