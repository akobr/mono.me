// In the root namespace like AreaAttribute, so a test writes [NoInputModel("…")] without a using.
namespace _42.Platform.UI.Admin.AutomationTests;

// A test of a case that has no input model, because it creates, enters and generates nothing, and picks nothing as its
// parameter (choices that it only walks through to look at each, such as the presets of a dialog, are none): the written
// exception from the rule that every test of a case takes its data from <Class>.json. The reason is one sentence that
// names what the test does, e.g. "It only opens Monitor by its old links and with an unknown tab, and looks at the tabs."
// Read by ScenarioModelsCheck only, which refuses it on a test that takes data: it changes nothing in the run, and the
// recordings do not depend on it (SourceDeclarations.Counts).
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoInputModelAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
