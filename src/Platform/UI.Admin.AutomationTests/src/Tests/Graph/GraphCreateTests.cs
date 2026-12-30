using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// Create: New annotation and Bulk create on Graph (the navbar and the empty state), the empty graph of a new project,
// a Reader without create actions, and the dialog state across browser Back.
[Area(Area.Graph)]
public sealed class GraphCreateTests : PlatformTest
{
    // The model of GraphCreate_NewInTopBar_OpensAnnotationInGraph (JsonModels).
    public static IEnumerable<TestDataRow<GraphAnnotationModel>> NewAnnotations()
        => JsonModels.Read<GraphAnnotationModel>(typeof(GraphCreateTests), nameof(GraphCreate_NewInTopBar_OpensAnnotationInGraph));

    // The model of GraphCreate_BulkCreateInEmptyProject_DrawsTree (JsonModels).
    public static IEnumerable<TestDataRow<GraphProjectModel>> EmptyProjects()
        => JsonModels.Read<GraphProjectModel>(typeof(GraphCreateTests), nameof(GraphCreate_BulkCreateInEmptyProject_DrawsTree));

    // The model of GraphCreate_Reader_HasNoCreateActions (JsonModels).
    public static IEnumerable<TestDataRow<GraphUnusedViewModel>> UnusedViews()
        => JsonModels.Read<GraphUnusedViewModel>(typeof(GraphCreateTests), nameof(GraphCreate_Reader_HasNoCreateActions));

    // GRA-CRE-01: New in the Graph top bar creates an annotation and opens it in the graph.
    // The navbar's New ("New annotation" on a phone) opens the shared dialog on Graph; a new subject opens in the
    // graph's detail with the graph's query (layout=force), and Focus afterwards starts from it, the key the detail
    // recorded. The subject comes from the JSON model (GraphCreateTests.json).
    [Test]
    [MethodDataSource(nameof(NewAnnotations))]
    [TestCase(128)]
    [UserRole(Role.Editor)]
    public async Task GraphCreate_NewInTopBar_OpensAnnotationInGraph(GraphAnnotationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var subject = Fill(declared).Annotation;

        var graph = new GraphPage(App, Routes);
        await Step(1, "Open the graph with the Force layout");
        await graph.OpenAsync(("layout", "force"));
        await Expect(graph.ReloadCatalogButton).ToBeEnabledAsync();
        if (App.IsPhone)
        {
            await Expect(graph.HeaderNewAnnotationButton).ToBeVisibleAsync();
            await Expect(graph.HeaderNewButton).ToHaveCountAsync(0);
            await Expect(graph.HeaderBulkCreateButton).ToHaveCountAsync(0);
        }
        else
        {
            await Expect(graph.HeaderNewButton).ToBeVisibleAsync();
            await Expect(graph.HeaderBulkCreateButton).ToBeVisibleAsync();
        }

        await Step(2, "Click \"New\"");
        var dialog = new NewAnnotationDialog(App);
        await dialog.OpenAsync();
        await Expect(dialog.TypeSelect).ToContainTextAsync("Execution");

        await Step(3, "Choose \"Subject\" in \"Type\" and fill \"Name\"");
        await dialog.SelectTypeAsync("Subject");
        await dialog.FillPartAsync("Name", subject["sbt.".Length..]);
        await Expect(dialog.KeyPreview).ToHaveAttributeAsync("title", subject);
        await Expect(dialog.CreateButton).ToBeEnabledAsync();

        await Step(4, "Click \"Create\"");
        await dialog.CreateButton.ClickAsync();
        await Expect(App.Toast($"{subject} created")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.GraphNode(subject));
        await App.ExpectQueryAsync("layout", "force");
        var detail = new GraphNodeDetail(App, Routes);
        await Expect(detail.Identity).ToHaveTextAsync(subject);

        await Step(5, "Close the detail and click \"Focus\"");
        await detail.CloseAsync();
        await graph.FocusAsync();
        await App.ExpectQueryAsync("focus", subject);
        await graph.ExpectFocusSummaryAsync(1, subject);
        await Expect(graph.FocusBadge(subject)).ToHaveTextAsync(subject);
    }

    // GRA-CRE-02: The empty graph of a new project offers New annotation and Bulk create, and Bulk create draws the
    // tree.
    // A new project's graph shows the empty state with both create actions inside the graph and no legend; Bulk create
    // from there draws the new tree once the catalog reloads (the project holds only it, so the totals are exact), and
    // Focus without a selection or a recent key starts from the most connected subject or responsibility, the subject. The
    // project's description and the execution come from the JSON model (GraphCreateTests.json).
    [Test]
    [MethodDataSource(nameof(EmptyProjects))]
    [DisposableProject]
    [TestCase(130)]
    [UserRole(Role.Owner)]
    public async Task GraphCreate_BulkCreateInEmptyProject_DrawsTree(GraphProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("description", PlatformData.Description(200));
        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var tree = new GraphTree(model.Execution);
        var project = await CreateDisposableProjectAsync(description: model.Description);

        await Step(1, "Open the new project's graph");
        var graph = new GraphPage(App, project);
        await graph.OpenAsync();
        await Expect(graph.EmptyState).ToBeVisibleAsync();
        await Expect(graph.EmptyStateDescription).ToBeVisibleAsync();
        await Expect(graph.Legend.Group).ToHaveCountAsync(0);
        await Expect(graph.Legend.TypesButton).ToHaveCountAsync(0);

        await Step(2, "Look at the graph");
        await Expect(graph.EmptyNewAnnotationButton).ToBeVisibleAsync();
        await Expect(graph.EmptyBulkCreateButton).ToBeVisibleAsync();
        await Expect(graph.OpenAsListButton).ToBeDisabledAsync();

        await Step(3, "Click \"Bulk create\" inside the graph");
        await graph.EmptyBulkCreateButton.ClickAsync();
        var bulkCreate = new BulkCreateDialog(App);
        await Expect(bulkCreate.Root).ToBeVisibleAsync();

        await Step(4, "Enter an execution key in \"Keys\" and click \"Create 1 annotation\"");
        await bulkCreate.EnterKeysAsync(tree.Execution);
        await bulkCreate.CreateAsync(1);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 5 annotations: 1 from the list and 4 missing ancestors.");

        await Step(5, "Click \"Done\"");
        await bulkCreate.CloseAsync();
        await App.ExpectAtAsync(project.Graph);
        await graph.WaitForCatalogAsync();
        await graph.WaitForLayoutAsync();
        await Expect(graph.EmptyState).ToHaveCountAsync(0);
        await graph.ExpectWholeViewSummaryAsync(5);
        await graph.Legend.OpenAsync();
        await graph.Legend.ExpectCountsAsync(1, 0, 1, 1, 1, 1, 0);
        await graph.Legend.CloseAsync();

        await Step(6, "Click \"Focus\"");
        await graph.FocusAsync();
        await App.ExpectQueryAsync("focus", tree.Subject);
        await graph.ExpectFocusSummaryAsync(5, tree.Subject, total: 5);
    }

    // GRA-CRE-03: A Reader has no create actions on Graph.
    // A Reader sees the graph (its summary, which an empty view shows too, as "0 annotations" beside the empty state)
    // without New, New annotation or Bulk create in the navbar, and the empty graph of a view that was never used has
    // neither buttons nor a legend. Nothing is written. The unused view comes from the JSON model (GraphCreateTests.json).
    [Test]
    [MethodDataSource(nameof(UnusedViews))]
    [TestCase(133)]
    [UserRole(Role.Reader)]
    public async Task GraphCreate_Reader_HasNoCreateActions(GraphUnusedViewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("unused", PlatformData.ViewName());
        var model = Fill(declared);

        var graph = new GraphPage(App, Routes);
        await Step(1, "Open the graph");
        await graph.OpenAsync();
        await Expect(graph.ReloadCatalogButton).ToBeEnabledAsync();
        await Expect(graph.SummaryText).ToBeVisibleAsync();
        var total = await graph.TotalAsync();
        await graph.ExpectOpenedSummaryAsync(total);
        if (total == 0)
        {
            await Expect(graph.EmptyState).ToBeVisibleAsync();
        }

        await Step(2, "Look at the top bar");
        await Expect(graph.HeaderNewButton).ToHaveCountAsync(0);
        await Expect(graph.HeaderNewAnnotationButton).ToHaveCountAsync(0);
        await Expect(graph.HeaderBulkCreateButton).ToHaveCountAsync(0);

        await Step(3, "Open the graph of an unused view");
        var unused = new GraphPage(App, Routes with { View = model.UnusedView });
        await unused.OpenAsync();
        await Expect(unused.EmptyState).ToBeVisibleAsync();
        await Expect(unused.Application.GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
        await Expect(unused.Legend.Group).ToHaveCountAsync(0);
        await Expect(unused.Legend.TypesButton).ToHaveCountAsync(0);
    }

    // GRA-CRE-04: A create dialog left open on Graph does not reopen on Annotations after Back.
    // Annotations and Graph share the open state of their dialogs, and Graph closes them when the route leaves (the
    // 424-130 regression): New left open on Graph is gone after Back on Annotations, whose New still opens and cancels
    // its own. Nothing is created.
    [Test]
    [TestCase(136)]
    [NoInputModel("It only opens the New annotation dialog on Graph, goes back in the browser while it is open, and opens and cancels it on Annotations.")]
    [UserRole(Role.Editor)]
    public async Task GraphCreate_DialogLeftOpen_DoesNotReopenOnAnnotations()
    {
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open Annotations and follow \"Graph\" in the navigation");
        await annotations.OpenAsync();
        await App.NavigateAsync("Graph");
        await App.ExpectAtAsync(Routes.Graph);

        await Step(2, "Click \"New\"");
        var dialog = new NewAnnotationDialog(App);
        await dialog.OpenAsync();

        await Step(3, "Go back in the browser");
        await Page.GoBackAsync();
        await App.ExpectAtAsync(Routes.Annotations);
        await annotations.WaitForCatalogAsync();
        await Expect(dialog.Root).ToHaveCountAsync(0);

        await Step(4, "Click \"New\" on Annotations, then \"Cancel\"");
        await dialog.OpenAsync();
        await dialog.CancelAsync();
    }
}
