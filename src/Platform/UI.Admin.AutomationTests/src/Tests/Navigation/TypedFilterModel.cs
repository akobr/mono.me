namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationShortcutTests.Shortcuts_GoTo_OpenSectionsOfLastView in NavigationShortcutTests.json: the text typed
// into "Filter annotations" key by key. It must be the keys of a go-to chain that leads away from the annotations, which a
// text box takes as text; any other text would make the check empty.
public sealed record TypedFilterModel(string Filter)
{
    public string Filter { get; } = ModelValue.Require(
        Filter,
        Filter is "go" or "gc" or "gg" or "gt" or "gs" or "ge",
        "must be the keys of a go-to chain that leads away from the annotations");
}
