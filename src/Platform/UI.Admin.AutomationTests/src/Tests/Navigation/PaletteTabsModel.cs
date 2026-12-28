namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationMenuTests.Navigation_ContributorMenu_HidesAdministration in NavigationMenuTests.json: the names of
// two tabs of Modeling typed into the command palette's search, one that every role may open and one that only an
// Administrator may.
public sealed record PaletteTabsModel(string Tab, string AdministratorTab);
