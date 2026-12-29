namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationMenuTests.Navigation_ReaderMenu_LocksEditingSections in NavigationMenuTests.json: the names typed
// into the command palette's search, a page of the view, then two of the page's tabs, one that every role may open and one
// that only an Administrator may.
public sealed record PalettePageAndTabsModel(string Page, string Tab, string AdministratorTab)
{
    public string AdministratorTab { get; } = ModelValue.Require(AdministratorTab, AdministratorTab == PaletteTabsModel.AdministratorOnly, "must be PaletteTabsModel.AdministratorOnly");
}
