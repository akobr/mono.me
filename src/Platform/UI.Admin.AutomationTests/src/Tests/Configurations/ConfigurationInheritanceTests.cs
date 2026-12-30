using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Inheritance: values a configuration inherits from its ancestors. Each test Bulk creates a unit, which creates its
// missing responsibility, the unit's only parent: the Effective tab merges the responsibility's configuration under the
// unit's own (and keeps it after Delete own), Composition names the step that set each line, and the header's
// breadcrumb, Lineage and Annotation lead to the parent and to the annotation. A deployed target's Responsibility or
// Unit template could add values and steps, so the tests look for their own values and read the steps' orders.
[Area(Area.Configurations)]
public sealed class ConfigurationInheritanceTests : PlatformTest
{
    // The model of Configurations_Effective_MergesParentConfiguration (JsonModels).
    public static IEnumerable<TestDataRow<InheritedConfigurationModel>> Merges()
        => JsonModels.Read<InheritedConfigurationModel>(typeof(ConfigurationInheritanceTests), nameof(Configurations_Effective_MergesParentConfiguration));

    // The model of Configurations_Composition_ShowsStepOfEachLine (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationCompositionModel>> Compositions()
        => JsonModels.Read<ConfigurationCompositionModel>(typeof(ConfigurationInheritanceTests), nameof(Configurations_Composition_ShowsStepOfEachLine));

    // The model of Configurations_BreadcrumbAndLineage_OpenParent (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationFilterModel>> Lineages()
        => JsonModels.Read<ConfigurationFilterModel>(typeof(ConfigurationInheritanceTests), nameof(Configurations_BreadcrumbAndLineage_OpenParent));

    // CFG-INH-01: A child's Effective merges the parent's configuration and keeps it after Delete own.
    // The responsibility stores shared and limit 1, the unit only limit 2: the unit's Edit tab holds its own content,
    // its Effective tab the merge, where the unit's limit wins. Once the unit's own configuration is deleted, Effective
    // shows the responsibility's values alone. Both documents come from the JSON model
    // (ConfigurationInheritanceTests.json).
    [Test]
    [MethodDataSource(nameof(Merges))]
    [TestCase(187)]
    [UserRole(Role.Editor)]
    public async Task Configurations_Effective_MergesParentConfiguration(InheritedConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var unit = model.Unit.Annotation;
        var parent = model.Responsibility.Annotation;
        var shared = ConfigurationText.Member(model.Responsibility.Document, "shared");
        var inheritedLimit = ConfigurationText.Member(model.Responsibility.Document, "limit");
        var limit = ConfigurationText.Member(model.Unit.Document, "limit");
        await ConfigurationSteps.BulkCreateAsync(App, Routes, unit);

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the responsibility's configuration, create and save its document");
        await configuration.OpenAsync(parent);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Responsibility.Document));

        await Step(2, "Open the unit's configuration, create and save its document");
        await configuration.OpenAsync(unit);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Unit.Document));
        await Expect(configuration.Editor).ToContainTextAsync(limit);
        await Expect(configuration.Editor).Not.ToContainTextAsync("\"shared\"");

        await Step(3, "Click the tab \"Effective\"");
        await configuration.OpenTabAsync("Effective");
        var effective = configuration.EffectiveView;
        await Expect(effective.MergeOrder).ToBeVisibleAsync();
        await Expect(effective.Document.Content).ToContainTextAsync(shared);
        await Expect(effective.Document.Content).ToContainTextAsync(limit);
        await Expect(effective.Document.Content).Not.ToContainTextAsync(inheritedLimit);

        await Step(4, "Back on \"Edit\", delete the own configuration");
        await configuration.OpenEditTabAsync(unit);
        var confirmation = configuration.DeleteOwnDialog(unit);
        await configuration.DeleteOwnButton.ClickAsync();
        await confirmation.ExpectOpenAsync();
        await confirmation.TypeConfirmationAsync(unit);
        await confirmation.ConfirmAsync("Delete");
        await Expect(App.Toast("Own configuration deleted; inherited values remain")).ToBeVisibleAsync();
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();

        await Step(5, "Click the tab \"Effective\"");

        // Nothing was edited since the delete, so the tab opens at once: an open "Discard changes?" would keep the Edit tab
        // and its URL (the bug fixed in 424-157).
        await configuration.EffectiveTab.ClickAsync();
        await App.ExpectAtAsync(Routes.ConfigurationTab(unit, "effective"));
        await Because("no dialog \"Discard changes?\" asks after the delete");
        await Expect(new DiscardChangesDialog(App).Root).ToHaveCountAsync(0);
        await Expect(effective.Document.Content).ToContainTextAsync(shared);
        await Expect(effective.Document.Content).ToContainTextAsync(inheritedLimit);
    }

    // CFG-INH-02: Composition shows the step that set each line and links the parent.
    // The unit's composition lists the responsibility's configuration (a link) and the unit's own content as steps;
    // the gutter marks shared with the responsibility's step and limit with the unit's, the toggle of the
    // responsibility's step names its first line in the status, its link opens the parent's Edit tab with the filter,
    // and Document drops the composition again. The documents and the filter come from the JSON model
    // (ConfigurationInheritanceTests.json).
    [Test]
    [MethodDataSource(nameof(Compositions))]
    [TestCase(192)]
    [UserRole(Role.Editor)]
    public async Task Configurations_Composition_ShowsStepOfEachLine(ConfigurationCompositionModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var unit = model.Unit.Annotation;
        var parent = model.Responsibility.Annotation;
        var limit = ConfigurationText.Member(model.Unit.Document, "limit");
        await ConfigurationSteps.BulkCreateAsync(App, Routes, unit);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(parent);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Responsibility.Document));
        await configuration.OpenAsync(unit);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Unit.Document));

        await App.GotoAsync(AppRoutes.WithQuery(Routes.ConfigurationTab(unit, "effective"), ("q", model.Filter)));
        var effective = configuration.EffectiveView;
        await Expect(effective.Document.Content).ToBeVisibleAsync();

        await Step(1, "Click \"Composition\"");
        await effective.ShowCompositionAsync();
        await Expect(effective.StepLink(parent)).ToBeVisibleAsync();
        await Expect(effective.Step(unit)).ToBeVisibleAsync();
        await Expect(effective.StepLink(unit)).ToHaveCountAsync(0);

        await Step(2, "Read the gutter markers of \"shared\" and \"limit\"");
        var parentStep = await effective.StepOrderAsync(parent);
        var unitStep = await effective.StepOrderAsync(unit);
        await effective.ExpectLineMarkerAsync(ConfigurationText.Member(model.Responsibility.Document, "shared"), parentStep);
        await effective.ExpectLineMarkerAsync(limit, unitStep);

        await Step(3, "Show the lines of the responsibility's step");
        var toggle = effective.StepToggle(parentStep);
        await toggle.ClickAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(effective.CompositionStatus).ToHaveTextAsync(new Regex($@"^Line \d+: step {Regex.Escape(parentStep)} · {Regex.Escape(parent)}$"));

        await Step(4, "Click the responsibility's link of the step");
        await effective.StepLink(parent).ClickAsync();
        await App.ExpectAtAsync(Routes.Configuration(parent));
        await App.ExpectQueryAsync("q", model.Filter);
        await App.ExpectQueryAsync("show", null);

        await Step(5, "Go back and click \"Document\"");
        await App.Page.GoBackAsync();
        await App.ExpectAtAsync(Routes.ConfigurationTab(unit, "effective"));
        await App.ExpectQueryAsync("show", "composition");
        await Expect(effective.StepsHeading).ToBeVisibleAsync();
        await effective.ShowDocumentAsync();
        await Expect(effective.CompositionGutter).ToHaveCountAsync(0);
        await Expect(effective.Document.Content).ToContainTextAsync(limit);
    }

    // CFG-INH-03: The breadcrumb and Lineage open the parent's configuration, and Annotation opens the annotation.
    // Neither annotation has a configuration: the unit's breadcrumb links its responsibility, Lineage lists the
    // responsibility (level 1, a link) and the unit (level 2), and both open the responsibility's configuration with
    // the filter, where Lineage is disabled; Annotation opens the responsibility's annotation without the filter. The
    // type names are the built-in ones: a renamed type is a preference of the browser, and every test has a fresh one.
    // The unit and the filter come from the JSON model (ConfigurationInheritanceTests.json).
    [Test]
    [MethodDataSource(nameof(Lineages))]
    [TestCase(210)]
    [UserRole(Role.Editor)]
    public async Task Configurations_BreadcrumbAndLineage_OpenParent(ConfigurationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var unit = model.Annotation;
        var parent = PlatformData.AncestorKey(unit, PlatformData.Responsibility);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, unit);

        var parentName = parent.Split('.')[^1];
        var unitName = unit.Split('.')[^1];

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the unit's configuration");
        await configuration.OpenFilteredAsync(unit, model.Filter);
        await Expect(configuration.BreadcrumbLink($"Responsibility {parentName}")).ToBeVisibleAsync();
        await Expect(configuration.BreadcrumbCurrent).ToHaveTextAsync($"Unit {unitName}");

        await Step(2, "Click \"Lineage\"");
        await configuration.LineageButton.ClickAsync();
        await Expect(configuration.LineagePopover).ToBeVisibleAsync();
        var levels = configuration.LineageLevels;
        await Expect(levels).ToHaveCountAsync(2);
        await Expect(levels.Nth(0).GetByText("1", new() { Exact = true })).ToBeVisibleAsync();
        var parentLink = levels.Nth(0).GetByRole(AriaRole.Link, new() { Name = parent, Exact = true });
        await Expect(parentLink).ToBeVisibleAsync();
        await Expect(levels.Nth(1).GetByText("2", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(levels.Nth(1).GetByText(unit, new() { Exact = true })).ToBeVisibleAsync();

        await Step(3, "Click the responsibility's link");
        await parentLink.ClickAsync();
        await ExpectParentConfigurationAsync(configuration, parent, model.Filter);
        await Expect(configuration.LineageButton).ToBeDisabledAsync();
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();

        await Step(4, "Go back and click the breadcrumb of the responsibility");
        await App.Page.GoBackAsync();
        await App.ExpectAtAsync(Routes.Configuration(unit));
        await configuration.BreadcrumbLink($"Responsibility {parentName}").ClickAsync();
        await ExpectParentConfigurationAsync(configuration, parent, model.Filter);

        await Step(5, "Click \"Annotation\"");
        await configuration.AnnotationLink.ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(parent));
        await App.ExpectQueryAsync("q", null);
        var annotation = new AnnotationDetail(App, Routes);
        await Expect(annotation.Panel.Root).ToBeVisibleAsync();
        await Expect(annotation.Heading).ToHaveTextAsync(parentName);
    }

    // The responsibility's Edit tab opened, with the filter.
    private async Task ExpectParentConfigurationAsync(ConfigurationDetail configuration, string parent, string filter)
    {
        await App.ExpectAtAsync(Routes.Configuration(parent));
        await App.ExpectQueryAsync("q", filter);
        await Expect(configuration.Region(parent)).ToBeVisibleAsync();
    }
}
