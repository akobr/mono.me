namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationMenuTests.Navigation_AdministratorMenu_ListsEveryEntryUnlocked in NavigationMenuTests.json: the text
// typed into the command palette's search, the name of a tab of Modeling, whose option the test picks.
public sealed record PaletteSearchModel(string Search)
{
    public string Search { get; } = ModelValue.Require(Search, Search == PaletteTabsModel.AdministratorOnly, "must be PaletteTabsModel.AdministratorOnly");
}
