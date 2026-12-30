using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// List and Navigation: the Configurations list (a grid from 768 px, a list of buttons on a phone) with the version and
// the author of each configuration, its detail opened and closed, the detail's tabs keeping the list's filter, and the
// page memory that brings the user back to the last configuration and tab of the section.
[Area(Area.Configurations)]
public sealed partial class ConfigurationNavigationTests : PlatformTest
{
    // The model of Configurations_List_ShowsVersionAndOpensDetail (JsonModels).
    public static IEnumerable<TestDataRow<ListedConfigurationModel>> ListedConfigurations()
        => JsonModels.Read<ListedConfigurationModel>(typeof(ConfigurationNavigationTests), nameof(Configurations_List_ShowsVersionAndOpensDetail));

    // The model of Configurations_Tabs_KeepFilterAndCloseToList (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationFilterModel>> TabFilters()
        => JsonModels.Read<ConfigurationFilterModel>(typeof(ConfigurationNavigationTests), nameof(Configurations_Tabs_KeepFilterAndCloseToList));

    // The model of Configurations_Section_ReopensLastConfiguration (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationFilterModel>> LastConfigurations()
        => JsonModels.Read<ConfigurationFilterModel>(typeof(ConfigurationNavigationTests), nameof(Configurations_Section_ReopensLastConfiguration));

    // CFG-NAV-01: A saved configuration is listed with its version and author, and its row opens the detail.
    // After Create empty and a save (v2) the filtered list counts 1 configuration; the grid's row shows the type's
    // name, the Name, the key, v2, the signed-in user as the author and "just now" (a phone's item the name, v2 and the
    // key). The row's Name cell opens the detail with the filter kept: beside the list from 768 px, over it on a phone.
    // The filter and the document come from the JSON model (ConfigurationNavigationTests.json).
    [Test]
    [MethodDataSource(nameof(ListedConfigurations))]
    [TestCase(228)]
    [UserRole(Role.Editor)]
    public async Task Configurations_List_ShowsVersionAndOpensDetail(ListedConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        Placeholders.Set("probe", PlatformData.Slug());
        var model = Fill(declared);
        var key = model.Annotation;
        var filter = model.Filter;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, key);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenFilteredAsync(key, filter);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.Indented(model.Document));

        await Step(1, "Close the detail");
        await configuration.ConfigurationPanel.CloseAsync();
        await App.ExpectAtAsync(Routes.Configurations);
        await App.ExpectQueryAsync("q", filter);
        var list = new ConfigurationsPage(App, Routes);
        await Expect(list.FilterCount).ToHaveTextAsync(OneOfTotal());

        // Without the filter the count is the view's total alone, of the same loaded list: what other tests of a deployed
        // target save meanwhile is not in it.
        await list.FilterAsync(string.Empty);
        await Because("without a filter the count is the total of the view");
        await Expect(list.FilterCount).ToHaveTextAsync(TotalOnly());
        var total = (await list.FilterCount.InnerTextAsync()).Trim();
        await list.FilterAsync(filter);
        await Because("the filter counts 1 of the same total");
        await Expect(list.FilterCount).ToHaveTextAsync($"1 of {total}");

        await Step(2, "Look at the key's row");
        var item = list.Item(key);
        var name = key.Split('.')[^1];
        if (list.HasGridLayout)
        {
            var author = await App.SignedInNameAsync();
            await Expect(list.ItemCell(key, ConfigurationsPage.TypeColumn)).ToHaveTextAsync("Responsibility");
            await Expect(list.ItemCell(key, ConfigurationsPage.NameColumn)).ToHaveTextAsync(name);
            await Expect(list.ItemCell(key, ConfigurationsPage.KeyColumn)).ToHaveTextAsync(key);
            await Expect(list.ItemCell(key, ConfigurationsPage.VersionColumn)).ToHaveTextAsync("v2");
            await Expect(list.ItemCell(key, ConfigurationsPage.AuthorColumn)).ToHaveTextAsync(author);
            await Expect(list.ItemCell(key, ConfigurationsPage.UpdatedColumn)).ToHaveTextAsync("just now");
        }
        else
        {
            // The item's own spans, matched exactly: its key line ("rst.<name>") contains the name and maybe "v2" too.
            await Expect(item.GetByText(name, new() { Exact = true })).ToBeVisibleAsync();
            await Expect(item.GetByText("v2", new() { Exact = true })).ToBeVisibleAsync();
            await Expect(item.GetByText(key, new() { Exact = true })).ToBeVisibleAsync();
        }

        await Step(3, "Click the row's name");
        await list.OpenItemAsync(item);
        await App.ExpectAtAsync(Routes.Configuration(key));
        await App.ExpectQueryAsync("q", filter);
        await Expect(configuration.Region(key)).ToBeVisibleAsync();
        await Expect(configuration.EditTab).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(2)).ToBeVisibleAsync();

        await Step(4, "Look at the layout");
        var panel = configuration.ConfigurationPanel;
        if (list.HasGridLayout)
        {
            await Expect(list.Filter).ToBeVisibleAsync();
            await Expect(panel.CloseButton).ToBeVisibleAsync();
        }
        else
        {
            await Expect(list.Filter).ToBeHiddenAsync();
            await Expect(item).ToBeHiddenAsync();
            await Expect(panel.BackButton).ToBeVisibleAsync();
        }
    }

    // CFG-NAV-02: The tabs keep the filter, and Close returns to the list.
    // Opened with the run's filter, every tab link (Effective, Resolved, Versions, Schema, back to Edit) keeps ?q= and
    // shows its content; Close returns to the list with the filter in its box and the key's row. The run's filter is
    // shared by the run's tests, so the count is not checked, and the virtualized grid is scrolled to the key's row
    // (ExpectListedAsync). The mock has no Responsibility type schema; a deployed target may have one. The filter comes
    // from the JSON model (ConfigurationNavigationTests.json).
    [Test]
    [MethodDataSource(nameof(TabFilters))]
    [TestCase(229)]
    [UserRole(Role.Editor)]
    public async Task Configurations_Tabs_KeepFilterAndCloseToList(ConfigurationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;
        var filter = model.Filter;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, key);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(key);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();

        await Step(1, "Open the configuration with the run's filter");
        await configuration.OpenFilteredAsync(key, filter);
        await Expect(configuration.Region(key)).ToBeVisibleAsync();
        await Expect(configuration.JsonMode).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(2, "Click the tab \"Effective\"");
        await configuration.OpenTabAsync("Effective");
        await ExpectAtFilteredAsync(Routes.ConfigurationTab(key, "effective"), filter);
        var effective = configuration.EffectiveView;
        await Expect(effective.MergeOrder).ToBeVisibleAsync();
        await Expect(effective.Document.Content).ToBeVisibleAsync();

        await Step(3, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        await ExpectAtFilteredAsync(Routes.ConfigurationTab(key, "resolved"), filter);
        var resolved = configuration.ResolvedView;
        await Expect(resolved.SecretsAlertTitle).ToBeVisibleAsync();
        await Expect(resolved.RevealButton).ToBeVisibleAsync();

        await Step(4, "Click the tab \"Versions\"");
        await configuration.OpenTabAsync("Versions");
        await ExpectAtFilteredAsync(Routes.ConfigurationTab(key, "versions"), filter);
        await configuration.Versions.WaitForTimelineAsync();
        await Expect(configuration.Versions.CurrentBadge(1)).ToBeVisibleAsync();

        await Step(5, "Click the tab \"Schema\"");
        await configuration.OpenTabAsync("Schema");
        await ExpectAtFilteredAsync(Routes.ConfigurationTab(key, "schema"), filter);
        var schema = configuration.CombinedSchema;
        await Expect(Target.IsMock ? schema.NoSchemaHeading : schema.NoSchemaHeading.Or(schema.AppliedSchemasHeading)).ToBeVisibleAsync();

        await Step(6, "Click the tab \"Edit\"");
        await configuration.OpenEditTabAsync(key);
        await App.ExpectQueryAsync("q", filter);
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(7, "Close the detail");
        await configuration.ConfigurationPanel.CloseAsync();
        await ExpectAtFilteredAsync(Routes.Configurations, filter);
        var list = new ConfigurationsPage(App, Routes);
        await Expect(list.Filter).ToHaveValueAsync(filter);
        await list.ExpectListedAsync(key);
    }

    // CFG-NAV-03: Returning to Configurations reopens the last configuration and tab.
    // The section remembers its last location in memory (not across a page load): from Annotations, the sidebar's
    // Configurations returns to the configuration's Versions tab with its filter. From within the section the plain
    // list stays plain: after Close, Configurations opens the list without a filter. Desktop only: the full-screen
    // detail of a phone has no navbar to open the navigation from. The filter comes from the JSON model
    // (ConfigurationNavigationTests.json).
    [Test]
    [MethodDataSource(nameof(LastConfigurations))]
    [TestCase(230)]
    [UserRole(Role.Editor)]
    [DesktopOnly]
    public async Task Configurations_Section_ReopensLastConfiguration(ConfigurationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;
        var filter = model.Filter;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, key);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(key);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();

        await Step(1, "Open the configuration's versions");
        await App.GotoAsync(AppRoutes.WithQuery(Routes.ConfigurationTab(key, "versions"), ("q", filter)));
        await configuration.Versions.WaitForTimelineAsync();
        await Expect(configuration.Versions.CurrentBadge(1)).ToBeVisibleAsync();

        await Step(2, "Follow the sidebar link \"Annotations\"");
        await App.NavigateAsync("Annotations");
        await App.ExpectAtAsync(Routes.Annotations);

        await Step(3, "Follow the sidebar link \"Configurations\"");
        await App.NavigateAsync("Configurations");
        await ExpectAtFilteredAsync(Routes.ConfigurationTab(key, "versions"), filter);
        await Expect(configuration.Versions.CurrentBadge(1)).ToBeVisibleAsync();

        await Step(4, "Click \"Close the detail\"");
        await configuration.ConfigurationPanel.CloseAsync();
        await ExpectAtFilteredAsync(Routes.Configurations, filter);

        await Step(5, "Follow the sidebar link \"Configurations\"");
        await App.NavigateAsync("Configurations");
        await App.ExpectAtAsync(Routes.Configurations);
        await App.ExpectQueryAsync("q", null);
        await Expect(App.Page).ToHaveURLAsync(PlainList());
        await Expect(new ConfigurationsPage(App, Routes).Filter).ToHaveValueAsync(string.Empty);
    }

    // "1 of <total>", the total in the browser's number format.
    [GeneratedRegex(@"^1 of \d[\d,.\s]*$")]
    private static partial Regex OneOfTotal();

    // The total alone, without a filter.
    [GeneratedRegex(@"^\d[\d,.\s]*$")]
    private static partial Regex TotalOnly();

    // The list without any query.
    [GeneratedRegex(@"/configurations$")]
    private static partial Regex PlainList();

    // The page is at the path with exactly the filter in ?q=.
    private async Task ExpectAtFilteredAsync(string path, string filter)
    {
        await App.ExpectAtAsync(path);
        await App.ExpectQueryAsync("q", filter);
    }
}
