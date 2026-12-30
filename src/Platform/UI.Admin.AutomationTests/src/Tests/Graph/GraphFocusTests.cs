using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// Focus and Filter: focus mode (?focus, ?depth), the key the Focus button starts from, the Focus depth spinbutton,
// Show everything and browser Back; the filter, which adds its matches in focus mode and only dims nodes in the whole
// view.
[Area(Area.Graph)]
public sealed class GraphFocusTests : PlatformTest
{
    // The model of GraphFocus_FocusAndDepth_ChangeNeighbourhood (JsonModels).
    public static IEnumerable<TestDataRow<GraphTreeModel>> FocusedTrees()
        => JsonModels.Read<GraphTreeModel>(typeof(GraphFocusTests), nameof(GraphFocus_FocusAndDepth_ChangeNeighbourhood));

    // The model of GraphFocus_Filter_AddsMatchesAndKeepsWholeView (JsonModels).
    public static IEnumerable<TestDataRow<GraphFilterModel>> FilteredTrees()
        => JsonModels.Read<GraphFilterModel>(typeof(GraphFocusTests), nameof(GraphFocus_Filter_AddsMatchesAndKeepsWholeView));

    // GRA-FOC-01: Focus starts from the last opened annotation, the depth changes the neighbourhood and Show
    // everything leaves it.
    // The detail records every opened key; once it is closed, Focus starts from the last one (the context of a new
    // tree in a fresh browser) and draws its neighbourhood: 3 annotations at depth 1, 4 at depth 2 and 5 at depth 3.
    // The depth replaces the URL, Focus and Show everything push it, so Back returns to the focus with its depth. The
    // execution comes from the JSON model (GraphFocusTests.json).
    [Test]
    [MethodDataSource(nameof(FocusedTrees))]
    [TestCase(60)]
    [UserRole(Role.Editor)]
    public async Task GraphFocus_FocusAndDepth_ChangeNeighbourhood(GraphTreeModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var tree = await CreateGraphTreeAsync(model.Execution);

        var graph = new GraphPage(App, Routes);
        var detail = new GraphNodeDetail(App, Routes);
        await Step(1, "Open the context's graph detail");
        await detail.OpenAsync(tree.Context);
        await Expect(detail.Identity).ToHaveTextAsync(tree.Context);

        await Step(2, "Click \"Close the detail\"");
        await detail.CloseAsync();
        await graph.WaitForCatalogAsync();

        // A view above 5,000 annotations (a grown deployed target) focused itself on the selected key already.
        var focused = await graph.IsLargeViewAsync();
        if (!focused)
        {
            await App.ExpectQueryAsync("focus", null);
            await Expect(graph.FocusButton).ToBeVisibleAsync();
            await Expect(graph.DepthInput).ToHaveCountAsync(0);
        }

        await Step(3, "Click \"Focus\"");
        if (!focused)
        {
            await graph.FocusButton.ClickAsync();
        }

        await App.ExpectQueryAsync("focus", tree.Context);
        await graph.ExpectFocusSummaryAsync(4, tree.Context);
        await Expect(graph.FocusBadge(tree.Context)).ToHaveTextAsync(tree.Context);
        await Expect(graph.DepthInput).ToHaveValueAsync("2");
        await Expect(graph.ShowEverythingButton).ToBeVisibleAsync();
        await Expect(graph.FocusButton).ToHaveCountAsync(0);

        await Step(4, "Click \"Decrement\" next to \"Focus depth\"");
        await graph.DecrementDepthButton.ClickAsync();
        await App.ExpectQueryAsync("depth", "1");
        await graph.ExpectFocusSummaryAsync(3, tree.Context, depth: 1);

        await Step(5, "Click \"Increment\" twice");
        await graph.IncrementDepthButton.ClickAsync();
        await App.ExpectQueryAsync("depth", null);
        await graph.IncrementDepthButton.ClickAsync();
        await App.ExpectQueryAsync("depth", "3");
        await graph.ExpectFocusSummaryAsync(5, tree.Context, depth: 3);

        await Step(6, "Click \"Show everything\"");
        await graph.ShowEverythingAsync();
        await App.ExpectQueryAsync("focus", null);
        await Expect(graph.FocusButton).ToBeVisibleAsync();
        await Expect(graph.DepthInput).ToHaveCountAsync(0);
        await Expect(graph.FocusBadge(tree.Context)).ToHaveCountAsync(0);
        await graph.ExpectWholeViewSummaryAsync(await graph.TotalAsync());

        await Step(7, "Go back in the browser");
        await Page.GoBackAsync();
        await App.ExpectQueryAsync("focus", tree.Context);
        await App.ExpectQueryAsync("depth", "3");
        await graph.ExpectFocusSummaryAsync(5, tree.Context, depth: 3);
    }

    // GRA-FOC-02: The filter adds its matches to the focus and keeps every node of the whole view.
    // In focus mode the filter's matches join the neighbourhood (an unconnected responsibility makes it 6, "+ filter
    // matches", and the legend counts it); in the whole view the filter only dims the nodes that do not match, all but the
    // one match, so the summary still counts every annotation of the view, the total of the filter's count. The execution,
    // the responsibility and the filter come from the JSON model (GraphFocusTests.json).
    [Test]
    [MethodDataSource(nameof(FilteredTrees))]
    [TestCase(62)]
    [UserRole(Role.Editor)]
    public async Task GraphFocus_Filter_AddsMatchesAndKeepsWholeView(GraphFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r2", PlatformData.AnnotationPart());
        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var tree = await CreateGraphTreeAsync(model.Execution, "Created 6 annotations: 2 from the list and 4 missing ancestors.", model.Unconnected);

        var graph = new GraphPage(App, Routes);
        await Step(1, "Open the graph focused on the subject");
        await graph.OpenAsync(("focus", tree.Subject));

        // The page reads the catalog only here, so every count of the view that follows is this total.
        var total = await graph.TotalAsync();
        await graph.ExpectFocusSummaryAsync(5, tree.Subject, total: total);
        await graph.ExpectFilterCountAsync(total: total);

        await Step(2, "Press \"/\" and type the key filter");

        // "/" focuses the filter from the page body.
        var query = model.Filter;
        await Page.Keyboard.PressAsync("/");
        await Expect(graph.Filter).ToBeFocusedAsync();
        await Page.Keyboard.TypeAsync(query);
        await App.ExpectQueryAsync("q", query);
        await graph.ExpectFilterCountAsync(1, total);
        await graph.ExpectFocusSummaryAsync(6, tree.Subject, withFilter: true, total: total);
        await graph.Legend.OpenAsync();
        await Expect(graph.Legend.PressedChips).ToHaveCountAsync(7);
        await graph.Legend.ExpectCountsAsync(2, 0, 1, 1, 1, 1, 0);
        await graph.Legend.CloseAsync();

        await Step(3, "Click \"Show everything\"");
        await graph.ShowEverythingAsync();
        await App.ExpectQueryAsync("q", query);
        await App.ExpectQueryAsync("focus", null);
        await graph.ExpectFilterCountAsync(1, total);
        await graph.ExpectWholeViewSummaryAsync(total);
        await graph.ExpectDimmedAsync(total - 1);

        await Step(4, "Click \"Clear the filter\"");
        await graph.ClearFilterButton.ClickAsync();
        await App.ExpectQueryAsync("q", null);
        await graph.ExpectFilterCountAsync(total: total);
        await graph.ExpectWholeViewSummaryAsync(total);
        await graph.ExpectDimmedAsync(0);
    }
}
