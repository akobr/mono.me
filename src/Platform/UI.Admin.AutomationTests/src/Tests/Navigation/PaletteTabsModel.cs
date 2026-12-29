namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationMenuTests.Navigation_ContributorMenu_HidesAdministration in NavigationMenuTests.json: the names of
// two tabs of Modeling typed into the command palette's search, one that every role may open and one that only an
// Administrator may.
public sealed record PaletteTabsModel(string Tab, string AdministratorTab)
{
    // The one tab of Modeling that only an Administrator may open. Two tests check only that the palette does not offer it,
    // which any wrong name passes; the Administrator's test picks it, so it fails when the product renames the tab.
    public const string AdministratorOnly = "Export & Import";

    public string AdministratorTab { get; } = ModelValue.Require(AdministratorTab, AdministratorTab == AdministratorOnly, "must be PaletteTabsModel.AdministratorOnly");
}
