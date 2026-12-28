namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationCommandPaletteTests.CommandPalette_PagesAndProjects_Navigate in
// NavigationCommandPaletteTests.json: the text typed into the command palette's search to find a page of the project, and
// the text typed into "Filter annotations", which matches nothing and must stay there.
public sealed record SearchAndFilterModel(string Search, string Filter);
