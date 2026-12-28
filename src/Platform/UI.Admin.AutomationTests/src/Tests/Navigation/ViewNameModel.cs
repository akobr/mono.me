namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationContextSwitcherTests.ContextSwitcher_PickView_KeepsSection in NavigationContextSwitcherTests.json,
// and of NavigationMenuTests.Navigation_OtherPages_KeepLastViewSections in NavigationMenuTests.json: the name of the view
// the test opens, which is never registered (views are implicit, so opening it writes nothing).
public sealed record ViewNameModel(string View);
