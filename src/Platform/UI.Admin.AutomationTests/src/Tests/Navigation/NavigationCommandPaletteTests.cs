using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// Command Palette: "Search…" (Ctrl/Meta+K) opens pages and projects, runs the editor actions, finds annotations and
// lists the recent ones, and switches the global theme. An option's name joins its label and its suffix
// ("SettingsProject"), and the palette filters about 100 ms after the input.
[Area(Area.Navigation)]
public sealed partial class NavigationCommandPaletteTests : PlatformTest
{
    // The model of CommandPalette_PagesAndProjects_Navigate (JsonModels).
    public static IEnumerable<TestDataRow<SearchAndFilterModel>> SearchesAndFilters()
        => JsonModels.Read<SearchAndFilterModel>(typeof(NavigationCommandPaletteTests), nameof(CommandPalette_PagesAndProjects_Navigate));

    // The model of CommandPalette_EditorActions_FindAndRecallAnnotation (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationSearchModel>> FoundAnnotations()
        => JsonModels.Read<AnnotationSearchModel>(typeof(NavigationCommandPaletteTests), nameof(CommandPalette_EditorActions_FindAndRecallAnnotation));

    // NAV-PAL-01: The command palette opens pages and projects, also from a text box.
    // Off a view page (where no annotation of a live catalog can rank first) the palette lists its groups, opens the
    // remembered project's Settings, and a project with the user's role as its suffix, the one that Organizations shows;
    // Ctrl/Meta+K opens it although the filter has the focus, which keeps its value after Escape, and "Switch project"
    // opens the organizations. The search for Settings and the filter come from the JSON model
    // (NavigationCommandPaletteTests.json).
    [Test]
    [MethodDataSource(nameof(SearchesAndFilters))]
    [TestCase(72)]
    public async Task CommandPalette_PagesAndProjects_Navigate(SearchAndFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("name", PlatformData.Slug("pal"));
        var model = Fill(declared);

        var annotations = new AnnotationsPage(App, Routes);
        var defaultView = Routes with { View = AppRoutes.DefaultView };
        await Step(1, "Open the annotations of the target view, then follow \"Organizations\"");
        await annotations.OpenAsync();
        await App.NavigateAsync("Organizations");
        await App.ExpectAtAsync(Routes.Organizations);
        var organizations = new OrganizationsPage(App, Routes);
        var role = await organizations.ProjectRoleAsync(Routes.Organization, Routes.Project);

        await Step(2, "Click \"Search…\"");
        var search = await App.OpenPaletteAsync();
        foreach (var group in new[] { "Pages", "Projects", "Actions", "Theme" })
        {
            await Expect(PaletteGroup(group)).ToBeVisibleAsync();
        }

        await Step(3, "Type \"Settings\" and pick the first option");
        await search.FillAsync(model.Search);
        await App.PickFirstPaletteOptionAsync($"{model.Search}Project");
        await App.ExpectAtAsync(Routes.Settings());

        await Step(4, "Press Ctrl+K, type the project and pick its option");
        await Page.Keyboard.PressAsync("ControlOrMeta+K");
        await Expect(App.CommandInput).ToBeVisibleAsync();
        var project = $"{Routes.Organization} / {Routes.Project}";
        await App.CommandInput.FillAsync(project);
        await App.PickFirstPaletteOptionAsync($"{project}{role}");
        await App.ExpectAtAsync(defaultView.Annotations);

        await Step(5, "Type a value that matches nothing into \"Filter annotations\" and press Ctrl+K");

        // The model's filter matches nothing, so the check that the filter keeps it can fail.
        await annotations.FilterAsync(model.Filter);
        await annotations.Filter.ClickAsync();
        await Expect(annotations.Filter).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("ControlOrMeta+K");
        await Expect(App.CommandInput).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(App.CommandPalette).ToBeHiddenAsync();
        await Expect(annotations.Filter).ToHaveValueAsync(model.Filter);

        await Step(6, "Follow \"Settings\", then run \"Switch project\" in the palette");
        await App.NavigateAsync("Settings");
        await App.ExpectAtAsync(Routes.Settings());
        await App.RunCommandAsync("Switch project");
        await App.ExpectAtAsync(Routes.Organizations);
        await Expect(organizations.Heading).ToBeVisibleAsync();
    }

    // NAV-PAL-02: The palette's editor actions create an annotation that the palette then finds and lists as recent.
    // On a view page with its catalog, the palette's Bulk create creates a responsibility and New annotation opens its
    // dialog; the palette then finds the responsibility by its key in "Annotations", opens its detail, and lists it in
    // "Recent" once the detail closed. The responsibility and the text that finds it come from the JSON model
    // (NavigationCommandPaletteTests.json).
    [Test]
    [MethodDataSource(nameof(FoundAnnotations))]
    [TestCase(75)]
    [UserRole(Role.Editor)]
    public async Task CommandPalette_EditorActions_FindAndRecallAnnotation(AnnotationSearchModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;
        await InstallRequestRecorderAsync();

        var configurations = new ConfigurationsPage(App, Routes);
        await Step(1, "Open the configurations of the target view");
        await configurations.OpenAsync();
        await Expect(configurations.Loading).ToBeHiddenAsync();
        await Expect(configurations.LoadedConfigurations).ToBeVisibleAsync();

        await Step(2, "Run \"Bulk create annotations\" in the palette");
        await App.RunCommandAsync("Bulk create annotations");
        await App.ExpectAtAsync(Routes.Annotations);
        var bulkCreate = new BulkCreateDialog(App);
        await Expect(bulkCreate.Root).ToBeVisibleAsync();
        await Step(3, "Enter the key, click \"Create 1 annotation\", then \"Done\"");
        await bulkCreate.EnterKeysAsync(key);
        await bulkCreate.CreateAsync(1);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
        await bulkCreate.CloseAsync();

        await Step(4, "Run \"New annotation\" in the palette");
        await ClearRecordedRequestsAsync();
        await App.RunCommandAsync("New annotation");
        var newAnnotation = new NewAnnotationDialog(App);
        await Expect(newAnnotation.Root).ToBeVisibleAsync();
        await newAnnotation.CancelAsync();
        await App.ExpectAtAsync(Routes.Annotations);
        await Verify("no request created or changed an annotation", async () =>
        {
            var requests = await RecordedRequestsAsync();
            var writes = requests.Where(request => request.Method != "GET" && request.Path.Contains("/annotations", StringComparison.Ordinal));
            await Assert.That(writes.Select(request => $"{request.Method} {request.Path}")).IsEmpty()
                .Because("Cancel creates nothing");
        });

        await Step(5, "Open the palette and type the key");

        // Not RunCommandAsync: the option's name starts with the annotation's name, not with its key.
        var search = await App.OpenPaletteAsync();
        await search.FillAsync(model.Search);
        var found = PaletteGroup("Annotations").GetByRole(AriaRole.Option).Filter(new() { HasText = key });
        await Expect(found).ToBeVisibleAsync();
        await Step(6, "Pick the annotation");
        await found.ClickAsync();
        await Expect(App.CommandPalette).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.Annotation(key));
        var detail = new AnnotationDetail(App, Routes);
        await Expect(detail.Identity).ToHaveTextAsync(key);

        await Step(7, "Close the detail and open the palette with an empty search");
        await detail.CloseAsync();
        await App.OpenPaletteAsync();
        await Expect(PaletteGroup("Recent").GetByRole(AriaRole.Option).Filter(new() { HasText = key })).ToBeVisibleAsync();
        await Step(8, "Press Escape");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(App.CommandPalette).ToBeHiddenAsync();
    }

    // NAV-PAL-03: The theme switches in the palette and on the Account page and is kept.
    // With a light browser scheme, the palette's Theme group switches the app to Dark, which a reload keeps and the
    // Account page shows; there Light and System switch it back, and System follows the browser's scheme. The top bar
    // has no theme button of its own.
    [Test]
    [TestCase(76)]
    [NoInputModel("It only switches the browser's theme through its three options, in the palette and on the Account page, and looks at the page.")]
    public async Task Theme_SwitchInPaletteAndAccount_IsKept()
    {
        await Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        var html = Page.Locator("html");
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view");
        await annotations.OpenAsync();
        await Expect(html).Not.ToHaveClassAsync(DarkClass());
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Color mode", Exact = true })).ToHaveCountAsync(0);

        await Step(2, "Open the palette with an empty search");

        // An empty search: typed, "Dark" could rank a live annotation first on a view page.
        await App.OpenPaletteAsync();
        var theme = PaletteGroup("Theme");
        foreach (var option in new[] { "System", "Light", "Dark" })
        {
            await Expect(theme.GetByRole(AriaRole.Option, new() { Name = option, Exact = true })).ToBeVisibleAsync();
        }

        await Step(3, "Pick \"Dark\"");
        await theme.GetByRole(AriaRole.Option, new() { Name = "Dark", Exact = true }).ClickAsync();
        await Expect(App.CommandPalette).ToBeHiddenAsync();
        await Expect(html).ToHaveClassAsync(DarkClass());

        await Step(4, "Reload the page");
        await App.GotoAsync(Routes.Annotations);
        await App.WaitForReadyAsync();
        await Expect(html).ToHaveClassAsync(DarkClass());

        await Step(5, "Open the user menu and pick \"Account\"");
        await App.OpenUserMenuAsync();
        await App.UserMenuItem("Account").ClickAsync();
        await App.ExpectAtAsync(Routes.Account);
        var account = new AccountPage(App, Routes);
        await Expect(account.ThemeTab("Dark")).ToHaveAttributeAsync("aria-selected", "true");

        await Step(6, "Click the tab \"Light\"");
        await account.SetThemeAsync("Light");
        await Expect(html).Not.ToHaveClassAsync(DarkClass());

        await Step(7, "Click the tab \"System\", then emulate a dark color scheme");
        await account.SetThemeAsync("System");
        await Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Expect(html).ToHaveClassAsync(DarkClass());
        await Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await Expect(html).Not.ToHaveClassAsync(DarkClass());
    }

    // The dark theme's class of <html>.
    [GeneratedRegex(@"\bdark\b")]
    private static partial Regex DarkClass();

    // A group of the open command palette by its label ("Recent", "Annotations", "Pages", "Projects", "Actions",
    // "Theme"): a listbox group labelled by it.
    private ILocator PaletteGroup(string label)
    {
        return App.CommandPalette.GetByRole(AriaRole.Group, new() { Name = label, Exact = true });
    }
}
