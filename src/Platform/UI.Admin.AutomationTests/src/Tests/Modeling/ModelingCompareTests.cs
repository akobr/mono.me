using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// Compare views: the effective configuration of a key in this view against another view of the project. A view is a
// project-wide change, so the test works in a disposable project, which starts with the default view only.
[Area(Area.Modeling)]
public sealed class ModelingCompareTests : PlatformTest
{
    // The diff of two configurations that differ in one line.
    private const string OneChange = "+1 −1 · 1 change";

    // The model of CompareViews_OtherView_PreselectedAndDiffed (JsonModels).
    public static IEnumerable<TestDataRow<ViewComparisonModel>> Comparisons()
        => JsonModels.Read<ViewComparisonModel>(typeof(ModelingCompareTests), nameof(CompareViews_OtherView_PreselectedAndDiffed));

    // MOD-CMP-01: Compare views is disabled without another view, then preselects it and shows the difference.
    // A new project has only its default view: the tab Compare views is disabled, and its address says there is no
    // other view. Once a second view exists and a new responsibility has a configuration in both views (a different
    // atCompare, the same shared), the tab is enabled and preselects the only other view (?to=). The picked key shows
    // the diff of the two effective documents in one changed line, and a ?to= that names the view itself is replaced by
    // the other view: a view is never compared with itself. The names and the two configurations come from the JSON
    // model (ModelingCompareTests.json).
    [Test]
    [MethodDataSource(nameof(Comparisons))]
    [TestCase(208)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task CompareViews_OtherView_PreselectedAndDiffed(ViewComparisonModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v", PlatformData.ViewName());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var modeling = new ModelingPage(App, project);
        await Step(1, "Open the Schemas tab of Modeling");
        await modeling.OpenAsync("schemas");
        await Expect(modeling.Tab("Compare views")).ToBeDisabledAsync();
        await Expect(modeling.Tab("Schemas")).ToBeEnabledAsync();

        var compare = new ModelingComparePage(App, project);
        await Step(2, "Open the Compare views tab");
        await compare.OpenAsync();
        await Expect(compare.NoOtherView).ToBeVisibleAsync();
        await Expect(compare.NoOtherViewDescription).ToBeVisibleAsync();
        await Expect(compare.PickPrompt).ToHaveCountAsync(0);

        var views = new ViewsPage(App, project);
        await Step(3, "Create a new view on the Views page");
        await views.OpenAsync();
        var other = await views.CreateViewAsync(model.OtherView);

        var key = model.Annotation;
        var here = model.Configuration["atCompare"]!.GetValue<string>();
        var there = model.OtherConfiguration["atCompare"]!.GetValue<string>();
        await Step(4, "Create the responsibility and its configuration in both views");
        await ConfigureAsync(project, key, model.Configuration);
        await ConfigureAsync(other, key, model.OtherConfiguration);

        // The key picker lists the keys with a configuration when the page loads, hence a new load after the setup.
        await Step(5, "Open the Compare views tab again");
        await compare.OpenAsync();
        await Expect(modeling.Tab("Compare views")).ToBeEnabledAsync();
        await App.ExpectQueryAsync("to", other.View);
        await Expect(compare.ViewPicker).ToHaveTextAsync(other.View);
        await Expect(compare.PickPrompt).ToBeVisibleAsync();
        await Expect(compare.KeyPicker).ToHaveTextAsync("Pick a key");

        await Step(6, "Pick the key in \"Annotation key\"");
        await compare.PickKeyAsync(key);
        await Expect(compare.KeyPicker).ToHaveTextAsync(key);
        await ExpectDiffAsync(compare, project.View, other.View, here, there);

        await Step(7, "Open Compare views with the default view as the other view");
        await compare.OpenAsync(to: project.View, key: key);
        await App.ExpectQueryAsync("to", other.View);
        await App.ExpectQueryAsync("key", key);
        await Expect(compare.ViewPicker).ToHaveTextAsync(other.View);
        await ExpectDiffAsync(compare, project.View, other.View, here, there);
    }

    // The diff of the key's effective documents, this view's with the other view's: one changed line, the view's value
    // on the left and the other's on the right under the views' names from lg; below it one unified editor with both.
    private async Task ExpectDiffAsync(ModelingComparePage compare, string view, string otherView, string here, string there)
    {
        await Expect(compare.DiffSummary).ToHaveTextAsync(OneChange);
        if (Page.ViewportSize is not { Width: < VersionsView.SplitDiffWidth })
        {
            await Expect(compare.DiffEditors).ToHaveCountAsync(2);
            await Expect(compare.DiffEditors.Nth(0)).ToContainTextAsync($"\"atCompare\": \"{here}\"");
            await Expect(compare.DiffEditors.Nth(1)).ToContainTextAsync($"\"atCompare\": \"{there}\"");
            var labels = compare.SideLabels(otherView);
            await Expect(labels.GetByText(view, new() { Exact = true })).ToBeVisibleAsync();
            await Expect(labels.GetByText(otherView, new() { Exact = true })).ToBeVisibleAsync();
        }
        else
        {
            await Expect(compare.DiffEditors).ToHaveCountAsync(1);
            await Expect(compare.DiffEditors).ToContainTextAsync($"\"atCompare\": \"{here}\"");
            await Expect(compare.DiffEditors).ToContainTextAsync($"\"atCompare\": \"{there}\"");
        }
    }

    // Bulk creates the key in the view of the routes and saves the document as its own configuration: Create empty (v1,
    // "Configuration created"), then the document (v2).
    private async Task ConfigureAsync(AppRoutes routes, string key, JsonObject document)
    {
        var annotations = new AnnotationsPage(App, routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var configuration = new ConfigurationDetail(App, routes);
        await configuration.OpenAsync(key);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await configuration.SetDocumentAsync(document.ToJsonString());
        await configuration.SaveAsync(2);
    }
}
