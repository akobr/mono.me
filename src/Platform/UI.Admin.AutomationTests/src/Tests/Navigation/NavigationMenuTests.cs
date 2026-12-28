using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// Navigation Menu: the sidebar (docked, the icon rail or the slideover), its sections and links, and their roles.
[Area(Area.Navigation)]
public sealed class NavigationMenuTests : PlatformTest
{
    // The lock badge of a menu entry that the role may only read.
    private const string LockBadge = "[data-slot=\"linkTrailingBadge\"]";

    // The model of Navigation_OtherPages_KeepLastViewSections (JsonModels).
    public static IEnumerable<TestDataRow<ViewNameModel>> UnregisteredViews()
        => JsonModels.Read<ViewNameModel>(typeof(NavigationMenuTests), nameof(Navigation_OtherPages_KeepLastViewSections));

    // The model of Navigation_AdministratorMenu_ListsEveryEntryUnlocked (JsonModels).
    public static IEnumerable<TestDataRow<PaletteSearchModel>> AdministratorSearches()
        => JsonModels.Read<PaletteSearchModel>(typeof(NavigationMenuTests), nameof(Navigation_AdministratorMenu_ListsEveryEntryUnlocked));

    // The model of Navigation_ContributorMenu_HidesAdministration (JsonModels).
    public static IEnumerable<TestDataRow<PaletteTabsModel>> ContributorSearches()
        => JsonModels.Read<PaletteTabsModel>(typeof(NavigationMenuTests), nameof(Navigation_ContributorMenu_HidesAdministration));

    // The model of Navigation_ReaderMenu_LocksEditingSections (JsonModels).
    public static IEnumerable<TestDataRow<PalettePageAndTabsModel>> ReaderSearches()
        => JsonModels.Read<PalettePageAndTabsModel>(typeof(NavigationMenuTests), nameof(Navigation_ReaderMenu_LocksEditingSections));

    // NAV-MNU-01: Navigation menu opens the pages of the view, the project and the app.
    // From the annotations, the navigation (the docked sidebar on a wide screen, the slideover behind "Open
    // navigation" on a phone or a tablet) opens pages of the view, the project and outside, and back: each with its
    // route and its own content.
    [Test]
    [Elementary]
    [TestCase(6)]
    [NoInputModel("It only follows the links of the navigation menu and looks at the pages they open.")]
    public async Task Navigation_MobileMenu_OpensPages()
    {
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view");
        await annotations.OpenAsync();

        await Step(2, "Follow \"Configurations\" in the navigation menu");
        await FollowAsync("Configurations", Routes.Configurations, new ConfigurationsPage(App, Routes).Filter);

        await Step(3, "Follow \"Values store\"");
        await FollowAsync("Values store", Routes.KeyValues, new KeyValuesPage(App, Routes).Search);

        await Step(4, "Follow \"Settings\"");
        await FollowAsync("Settings", Routes.Settings(), new ProjectSettingsPage(App, Routes).ProjectHeading);

        await Step(5, "Follow \"Organizations\"");
        await FollowAsync("Organizations", Routes.Organizations, new OrganizationsPage(App, Routes).Heading);

        await Step(6, "Follow \"Annotations\"");
        await FollowAsync("Annotations", Routes.Annotations, annotations.Filter);

        // Follows the menu's link and expects its page with its own content.
        async Task FollowAsync(string link, string path, ILocator content)
        {
            await App.NavigateAsync(link);
            await App.ExpectAtAsync(path);
            await Expect(content).ToBeVisibleAsync();
        }
    }

    // NAV-MNU-02: Pages outside the view keep the sections of the last view.
    // After a view of the project, the project's settings, the organization's overview, the organizations and the
    // account keep the menu's view section of that view (its label and its links), so "Annotations" leads back into it.
    // The view is a generated name that is never registered: views are implicit, so opening it writes nothing. The
    // view's name comes from the JSON model (NavigationMenuTests.json).
    [Test]
    [MethodDataSource(nameof(UnregisteredViews))]
    [TestCase(22)]
    public async Task Navigation_OtherPages_KeepLastViewSections(ViewNameModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("g", PlatformData.ViewName());
        var model = Fill(declared);

        var view = Routes with { View = model.View };

        await Step(1, "Open the configurations of a new view");
        await App.GotoAsync(view.Configurations);
        await App.WaitForReadyAsync();
        await Expect(new ConfigurationsPage(App, view).EmptyViewHeading).ToBeVisibleAsync();
        var menu = await App.MenuAsync();
        var label = App.NavigationViewLabel(menu, view.View);
        await Expect(label).ToBeVisibleAsync();
        await Expect(label.GetByText("prod", new() { Exact = true })).ToHaveCountAsync(0);
        await App.CloseMenuAsync();

        await Step(2, "Follow \"Settings\"");
        await FollowAsync("Settings", Routes.Settings());

        await Step(3, "Follow \"Overview\"");
        await FollowAsync("Overview", Routes.OrganizationOverview);

        await Step(4, "Follow \"Organizations\"");
        await FollowAsync("Organizations", Routes.Organizations);

        await Step(5, "Follow \"Account\"");
        await FollowAsync("Account", Routes.Account);

        await Step(6, "Follow \"Annotations\"");
        await App.NavigateAsync("Annotations");
        await App.ExpectAtAsync(view.Annotations);
        await Expect(new AnnotationsPage(App, view).EmptyState).ToBeVisibleAsync();

        // Follows the menu's link and expects its page with the menu's view section of the last view.
        async Task FollowAsync(string link, string path)
        {
            await App.NavigateAsync(link);
            await App.ExpectAtAsync(path);
            menu = await App.MenuAsync();
            await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Annotations", Exact = true })).ToHaveAttributeAsync("href", $"/{view.Annotations}");
            await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true })).ToHaveAttributeAsync("href", $"/{view.Settings()}");
            await Expect(App.NavigationViewLabel(menu, view.View)).ToBeVisibleAsync();
            await App.CloseMenuAsync();
        }
    }

    // NAV-MNU-03: An Administrator's menu lists every entry without locks.
    // An Administrator (or Owner) of the project gets the five view entries in their order without a lock, every page of
    // the project and none of the old pages merged into others, the organization's overview and the global entries;
    // the palette offers Modeling's Export & Import tab and opens it. The search typed into the palette comes from the JSON
    // model (NavigationMenuTests.json).
    [Test]
    [MethodDataSource(nameof(AdministratorSearches))]
    [TestCase(24)]
    [UserRole(Role.Admin)]
    public async Task Navigation_AdministratorMenu_ListsEveryEntryUnlocked(PaletteSearchModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view");
        await annotations.OpenAsync();

        var menu = await App.MenuAsync();
        var viewEntries = ViewEntries(menu);
        await Expect(viewEntries).ToHaveTextAsync(["Annotations", "Configurations", "Values store", "Graph", "Modeling"]);
        await Expect(viewEntries.Nth(2)).ToHaveAttributeAsync("href", $"/{Routes.KeyValues}");
        await Step(2, "Look at the five view entries");
        await Expect(viewEntries.Locator(LockBadge)).ToHaveCountAsync(0);

        await Step(3, "Look at the \"Project\" section");
        foreach (var path in new[] { Routes.Views, Routes.Members, Routes.Machines, Routes.Settings(), Routes.Monitor() })
        {
            await Expect(App.NavigationMenuLink(menu, path)).ToHaveCountAsync(1);
        }

        await Step(4, "Look for the old pages that were merged into others");
        foreach (var page in new[] { "invitations", "certificates", "secrets", "audit", "usage" })
        {
            await Expect(App.NavigationMenuLink(menu, Routes.OldProjectPage(page))).ToHaveCountAsync(0);
        }

        await Step(5, "Look at the \"Organization\" section and the global entries");
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Overview", Exact = true })).ToHaveAttributeAsync("href", $"/{Routes.OrganizationOverview}");
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Organizations", Exact = true })).ToHaveAttributeAsync("href", $"/{Routes.Organizations}");
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Account", Exact = true })).ToHaveAttributeAsync("href", $"/{Routes.Account}");
        await App.CloseMenuAsync();

        await Step(6, "Follow \"Views\", then run \"Export & Import\" in the command palette");

        // The Views page has no catalog, so no annotation of a live catalog ranks before the tab.
        await App.NavigateAsync("Views");
        await App.ExpectAtAsync(Routes.Views);
        var search = await App.OpenPaletteAsync();
        await search.FillAsync(model.Search);
        await App.PickFirstPaletteOptionAsync($"{model.Search}Modeling");
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));
    }

    // NAV-MNU-04: A Contributor's menu leaves out Members, Monitor and Export & Import.
    // A Contributor of the project gets the five view entries without a lock, Views, Machines and Settings of the
    // project but neither Members nor Monitor, and in the palette the editor actions and the Modeling tabs without
    // Export & Import (an Administrator's tab). The tabs typed into the palette come from the JSON model
    // (NavigationMenuTests.json).
    [Test]
    [MethodDataSource(nameof(ContributorSearches))]
    [TestCase(27)]
    [UserRole(Role.Contributor)]
    public async Task Navigation_ContributorMenu_HidesAdministration(PaletteTabsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the project and wait for the catalog");
        await annotations.OpenAsync();
        await annotations.WaitForCatalogAsync();

        var menu = await App.MenuAsync();
        var viewEntries = ViewEntries(menu);
        await Expect(viewEntries).ToHaveTextAsync(["Annotations", "Configurations", "Values store", "Graph", "Modeling"]);
        await Expect(viewEntries.Locator(LockBadge)).ToHaveCountAsync(0);

        await Step(2, "Look at the \"Project\" section");
        foreach (var path in new[] { Routes.Views, Routes.Machines, Routes.Settings() })
        {
            await Expect(App.NavigationMenuLink(menu, path)).ToHaveCountAsync(1);
        }

        await Expect(App.NavigationMenuLink(menu, Routes.Members)).ToHaveCountAsync(0);
        await Expect(App.NavigationMenuLink(menu, Routes.Monitor())).ToHaveCountAsync(0);
        await App.CloseMenuAsync();

        await Step(3, "Open the command palette with an empty search");
        var search = await App.OpenPaletteAsync();
        await Expect(ExactOption("New annotation")).ToBeVisibleAsync();
        await Expect(ExactOption("Bulk create annotations")).ToBeVisibleAsync();

        await Step(4, "Type \"Schemas\"");
        await search.FillAsync(model.Tab);
        await Expect(ExactOption($"{model.Tab}Modeling")).ToBeVisibleAsync();

        await Step(5, "Type \"Export & Import\"");

        // The filter applies about 100 ms after the input: once the first tab's option has gone, the result is final.
        await search.FillAsync(model.AdministratorTab);
        await Expect(App.PaletteOption(model.Tab)).ToHaveCountAsync(0);
        await Expect(App.PaletteOption(model.AdministratorTab)).ToHaveCountAsync(0);

        await Step(6, "Press Escape");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(App.CommandPalette).ToBeHiddenAsync();
    }

    // NAV-MNU-05: A Reader's menu locks the editing sections.
    // A Reader of the project finds Annotations, Configurations, Values store and Modeling locked read-only (the icon
    // rail's tooltips say why) and Graph open, only Views and Settings of the project, and a palette without the editor
    // actions, with Modeling's tabs but without Export & Import (an Administrator's tab). The page and the tabs typed into
    // the palette come from the JSON model (NavigationMenuTests.json).
    [Test]
    [MethodDataSource(nameof(ReaderSearches))]
    [TestCase(30)]
    [UserRole(Role.Reader)]
    public async Task Navigation_ReaderMenu_LocksEditingSections(PalettePageAndTabsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the project and wait for the catalog");
        await annotations.OpenAsync();
        await annotations.WaitForCatalogAsync();

        var menu = await App.MenuAsync();
        foreach (var path in new[] { Routes.Annotations, Routes.Configurations, Routes.KeyValues, Routes.Modeling })
        {
            await Expect(App.NavigationMenuLink(menu, path).Locator(LockBadge)).ToHaveCountAsync(1);
        }

        await Expect(App.NavigationMenuLink(menu, Routes.Graph)).ToHaveCountAsync(1);
        await Expect(App.NavigationMenuLink(menu, Routes.Graph).Locator(LockBadge)).ToHaveCountAsync(0);

        await Step(2, "Look at the \"Project\" section");

        // The project's links outside the view: only Views and Settings.
        await Expect(menu.Locator($"a[href^=\"/{Routes.ProjectRoot}/\"]:not([href^=\"/{Routes.ViewRoot}/\"])")).ToHaveCountAsync(2);
        await Expect(App.NavigationMenuLink(menu, Routes.Views)).ToHaveCountAsync(1);
        await Expect(App.NavigationMenuLink(menu, Routes.Settings())).ToHaveCountAsync(1);
        foreach (var path in new[] { Routes.Members, Routes.Machines, Routes.Monitor() })
        {
            await Expect(App.NavigationMenuLink(menu, path)).ToHaveCountAsync(0);
        }

        await App.CloseMenuAsync();

        // The lock's tooltip shows only in the icon rail and only on a mouse hover, which a phone does not have: the step is
        // a desktop's only.
        if (!App.IsPhone)
        {
            await Step(3, "Hover the Annotations entry, then the Modeling entry, in the icon rail");
            await Page.SetViewportSizeAsync(1100, 900);
            await Expect(App.ExpandSidebarButton).ToBeVisibleAsync();
            var rail = App.DockedNavigationMenu;

            var annotationsEntry = App.NavigationMenuLink(rail, Routes.Annotations);
            await annotationsEntry.HoverAsync();
            await Expect(annotationsEntry).ToHaveAccessibleDescriptionAsync("Read-only for your role");

            // The tooltip closes once the mouse leaves its entry, before the next one opens.
            await Page.Mouse.MoveAsync(700, 450);
            var modelingEntry = App.NavigationMenuLink(rail, Routes.Modeling);
            await modelingEntry.HoverAsync();
            await Expect(modelingEntry).ToHaveAccessibleDescriptionAsync("Read-only for your role");
            await Page.Mouse.MoveAsync(700, 450);
        }

        await Step(4, "Open the command palette with an empty search");
        var search = await App.OpenPaletteAsync();
        await Expect(ExactOption("Switch project")).ToBeVisibleAsync();
        await Expect(ExactOption("New annotation")).ToHaveCountAsync(0);
        await Expect(ExactOption("Bulk create annotations")).ToHaveCountAsync(0);

        await Step(5, "Type \"Modeling\", then \"Schemas\", then \"Export & Import\"");
        await search.FillAsync(model.Page);
        await Expect(ExactOption($"{model.Page}View · {Routes.View}")).ToBeVisibleAsync();

        // A lock means read-only, not closed, so the palette lists the Modeling tabs of the Reader's role.
        await search.FillAsync(model.Tab);
        await Expect(ExactOption($"{model.Tab}Modeling")).ToBeVisibleAsync();

        // The filter applies about 100 ms after the input: once the first tab's option has gone, the result is final.
        await search.FillAsync(model.AdministratorTab);
        await Expect(App.PaletteOption(model.Tab)).ToHaveCountAsync(0);
        await Expect(App.PaletteOption(model.AdministratorTab)).ToHaveCountAsync(0);

        await Step(6, "Press Escape");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(App.CommandPalette).ToBeHiddenAsync();
    }

    // NAV-MNU-06: Unpinning the sidebar moves the menu behind Open navigation and is kept.
    // On a desktop, "Unpin sidebar" replaces the docked sidebar with the slideover "Navigation" behind "Open navigation",
    // whose links navigate and close it; the browser keeps the choice over a reload, and the palette pins it again.
    [Test]
    [TestCase(33)]
    [NoInputModel("It only unpins the sidebar, follows a link of its menu and pins it again with the palette's action.")]
    [DesktopOnly]
    public async Task Sidebar_Unpin_MovesMenuBehindButtonAndIsKept()
    {
        // The precondition's 1440x900: [DesktopOnly] runs from 1024 px, and below 1280 px the docked sidebar starts as
        // the icon rail, which has neither "Unpin sidebar" nor link names.
        await Page.SetViewportSizeAsync(1440, 900);
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view");
        await annotations.OpenAsync();
        await Expect(App.Sidebar).ToBeVisibleAsync();
        await Expect(App.UnpinSidebarButton).ToBeVisibleAsync();
        await Expect(App.OpenNavigationButton).ToBeHiddenAsync();

        await Step(2, "Click \"Unpin sidebar\"");
        await App.UnpinSidebarButton.ClickAsync();
        await Expect(App.Sidebar).ToHaveCountAsync(0);
        await Expect(App.OpenNavigationButton).ToBeVisibleAsync();

        await Step(3, "Click \"Open navigation\"");
        await App.OpenNavigationButton.ClickAsync();
        var navigation = App.UnpinnedNavigationDialog;
        await Expect(navigation).ToBeVisibleAsync();
        await Expect(navigation.GetByRole(AriaRole.Link, new() { Name = "Organizations", Exact = true })).ToBeVisibleAsync();
        await Expect(App.PinSidebarButton).ToBeVisibleAsync();

        await Step(4, "Follow \"Configurations\" in the dialog");

        // Not App.NavigateAsync: behind the open slideover "Open navigation" is aria-hidden, so at this width it would
        // take the docked sidebar's branch; the step follows the dialog's own link.
        await navigation.GetByRole(AriaRole.Link, new() { Name = "Configurations", Exact = true }).ClickAsync();
        await App.ExpectAtAsync(Routes.Configurations);
        await Expect(navigation).ToBeHiddenAsync();

        await Step(5, "Reload the page");
        await App.GotoAsync(Routes.Configurations);
        await App.WaitForReadyAsync();
        await Expect(App.OpenNavigationButton).ToBeVisibleAsync();
        await Expect(App.Sidebar).ToHaveCountAsync(0);

        await Step(6, "Run \"Pin the sidebar\" in the command palette");
        await App.RunCommandAsync("Pin the sidebar");
        await Expect(App.Sidebar).ToBeVisibleAsync();
        await Expect(App.UnpinSidebarButton).ToBeVisibleAsync();
        await Expect(App.OpenNavigationButton).ToBeHiddenAsync();
    }

    // NAV-MNU-07: The icon rail expands and collapses, and [ toggles the docked sidebar.
    // Between 1024 and 1279 px the docked sidebar starts as the icon rail, whose links have no names; "Expand sidebar"
    // and "Collapse sidebar" switch it, widening the window expands it, and "[" (with no text box focused) toggles it.
    [Test]
    [TestCase(35)]
    [NoInputModel("It only expands and collapses the sidebar, by its buttons, by the width of the window and by its key.")]
    [DesktopOnly]
    public async Task Sidebar_IconRail_ExpandsCollapsesAndToggles()
    {
        await Step(1, "Set the viewport to 1100×900 and open the annotations");
        await Page.SetViewportSizeAsync(1100, 900);
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();

        var configurationsByName = Page.GetByRole(AriaRole.Link, new() { Name = "Configurations", Exact = true });
        await Expect(App.ExpandSidebarButton).ToBeVisibleAsync();
        await Expect(App.NavigationMenuLink(App.DockedNavigationMenu, Routes.Configurations)).ToBeVisibleAsync();
        await Expect(configurationsByName).ToHaveCountAsync(0);

        await Step(2, "Click \"Expand sidebar\"");
        await App.ExpandSidebarButton.ClickAsync();
        await Expect(configurationsByName).ToBeVisibleAsync();
        await Expect(App.CollapseSidebarButton).ToBeVisibleAsync();

        await Step(3, "Click \"Collapse sidebar\"");
        await App.CollapseSidebarButton.ClickAsync();
        await Expect(App.ExpandSidebarButton).ToBeVisibleAsync();
        await Expect(configurationsByName).ToHaveCountAsync(0);

        await Step(4, "Set the viewport to 1440×900");
        await Page.SetViewportSizeAsync(1440, 900);
        await Expect(App.CollapseSidebarButton).ToBeVisibleAsync();
        await Expect(configurationsByName).ToBeVisibleAsync();

        await Step(5, "Press \"[\"");
        await App.PressShortcutAsync("[");
        await Expect(App.ExpandSidebarButton).ToBeVisibleAsync();
        await Expect(configurationsByName).ToHaveCountAsync(0);

        await Step(6, "Press \"[\" again");
        await App.PressShortcutAsync("[");
        await Expect(App.CollapseSidebarButton).ToBeVisibleAsync();
        await Expect(configurationsByName).ToBeVisibleAsync();
    }

    // The entries of the menu's view section, in their order: the links into the view of the routes.
    private ILocator ViewEntries(ILocator menu)
    {
        return menu.Locator($"a[href^=\"/{Routes.ViewRoot}/\"]");
    }

    // An option of the open command palette by its whole name (the label and its suffix: "SchemasModeling").
    private ILocator ExactOption(string name)
    {
        return App.CommandPalette.GetByRole(AriaRole.Option, new() { Name = name, Exact = true });
    }
}
