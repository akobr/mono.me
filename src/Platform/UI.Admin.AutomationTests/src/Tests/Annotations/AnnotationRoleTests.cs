using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Role Access: what a Reader and a user who is exactly Contributor may do with annotations. The area hides what a
// role may not do (no lock texts): the create actions, the bulk bar, the save bar and Delete need Contributor.
[Area(Area.Annotations)]
public sealed partial class AnnotationRoleTests : PlatformTest
{
    // The model of AnnotationAccess_Reader_HasNoCreateActions (JsonModels).
    public static IEnumerable<TestDataRow<EmptyViewModel>> EmptyViews()
        => JsonModels.Read<EmptyViewModel>(typeof(AnnotationRoleTests), nameof(AnnotationAccess_Reader_HasNoCreateActions));

    // The model of AnnotationAccess_Contributor_CreatesEditsDeletes (JsonModels).
    public static IEnumerable<TestDataRow<NewAnnotationModel>> EditedSubjects()
        => JsonModels.Read<NewAnnotationModel>(typeof(AnnotationRoleTests), nameof(AnnotationAccess_Contributor_CreatesEditsDeletes));

    // ANN-ROL-01: A Reader gets no create actions, not even in an empty view.
    // In the Reader's project the annotations page has its filter but neither New, New annotation nor Bulk create, in
    // the navbar or in an empty state; a view nobody wrote to shows the empty state with its text and no buttons. The
    // test writes nothing, so the view stays unregistered. The view's name comes from the JSON model
    // (AnnotationRoleTests.json).
    [Test]
    [MethodDataSource(nameof(EmptyViews))]
    [TestCase(223)]
    [UserRole(Role.Reader)]
    public async Task AnnotationAccess_Reader_HasNoCreateActions(EmptyViewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("v", PlatformData.ViewName());
        var model = Fill(declared);

        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the Annotations page");
        await annotations.OpenAsync();
        await Expect(annotations.Filter).ToBeVisibleAsync();
        await annotations.ExpectNoCreateActionsAsync();

        await Step(2, "Open the Annotations page of an empty view");
        var empty = new AnnotationsPage(App, Routes with { View = model.View });
        await empty.OpenAsync();
        await Expect(empty.EmptyState).ToBeVisibleAsync();
        await Expect(empty.EmptyStateBlock.GetByText("Create the first annotations, or import them with the sform CLI.", new() { Exact = true })).ToBeVisibleAsync();
        await empty.ExpectNoCreateActionsAsync();
        await Expect(empty.FilterCount).ToHaveTextAsync("0");
    }

    // ANN-ROL-02: Exactly a Contributor can create, edit and delete.
    // In the Contributor's project the create actions are there; Bulk create creates a subject, which the filter lists.
    // On the grid its row's checkbox brings the bulk bar, which Clear selection removes. The detail is editable (no
    // Read-only badge) and saves a title, and Delete removes the subject from the list. The key, the title and the filter
    // come from the JSON model (AnnotationRoleTests.json).
    [Test]
    [MethodDataSource(nameof(EditedSubjects))]
    [TestCase(225)]
    [UserRole(Role.Contributor)]
    public async Task AnnotationAccess_Contributor_CreatesEditsDeletes(NewAnnotationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var key = model.Key;
        var title = model.Title;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        var newAnnotation = new NewAnnotationDialog(App);
        await Step(1, "Open the Annotations page");
        await annotations.OpenAsync();

        if (App.IsPhone)
        {
            await Expect(newAnnotation.NewAnnotationButton).ToBeVisibleAsync();
        }
        else
        {
            await Expect(annotations.BulkCreateButton).ToBeVisibleAsync();
            await Expect(newAnnotation.NewButton).ToBeVisibleAsync();
        }

        await Step(2, "Bulk create a new subject");
        var bulkCreate = await annotations.OpenBulkCreateAsync();
        await bulkCreate.EnterKeysAsync(key);
        await bulkCreate.CreateAsync(1);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
        await bulkCreate.CloseAsync();

        await Step(3, "Filter by the key, select its row and clear the selection");
        await annotations.FilterAsync(model.Filter);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();
        if (Page.ViewportSize is not { Width: < AnnotationsPage.GridWidth })
        {
            await annotations.RowCheckbox(key).ClickAsync();
            await Expect(annotations.BulkBar.SelectedCount).ToHaveTextAsync("1 selected");
            await annotations.BulkBar.ClearSelectionButton.ClickAsync();
            await Because("the \"Bulk actions\" toolbar is gone");
            await Expect(annotations.BulkBar.Root).ToHaveCountAsync(0);
        }

        await Step(4, "Open the subject, fill \"Title\" and click \"Save\"");
        await annotations.OpenAnnotationFromListAsync(key);
        await Expect(detail.Identity).ToHaveTextAsync(key);
        await Because("no \"Read-only\" badge is shown");
        await Expect(form.ReadOnlyBadge).ToHaveCountAsync(0);
        await form.Title.FillAsync(title);
        await form.ClickSaveAsync();

        await Step(5, "Choose \"Delete\" in \"More actions\" and confirm");
        await detail.DeleteAsync(key);
        await Expect(annotations.Item(key)).ToHaveCountAsync(0);
        await Expect(annotations.NoMatchingAnnotations).ToBeVisibleAsync();
    }

    // ANN-ROL-03: A Reader sees an existing annotation read-only, without a bulk bar.
    // The seed of the mock's Reader project lists annotations. A Reader may check a row of the grid but gets no bulk
    // bar; the first annotation's detail has the Read-only badge, disabled fields and no save bar or Add value, a
    // read-only JSON document, and no Delete under More actions.
    [Test]
    [TestCase(226)]
    [NoInputModel("It only opens the first annotation of the Reader's project and looks at what a Reader may not change.")]
    [UserRole(Role.Reader)]
    [MockOnly("the seed annotations of the Reader project, which a Reader cannot create")]
    public async Task AnnotationAccess_Reader_SeesDetailReadOnly()
    {
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        var grid = Page.ViewportSize is not { Width: < AnnotationsPage.GridWidth };
        await Step(1, "Open the Annotations page");
        await annotations.OpenAsync();
        await Expect(grid ? annotations.AnnotationGrid : annotations.AnnotationList).ToBeVisibleAsync();
        await Expect(annotations.AnnotationRows.First).ToBeVisibleAsync();
        await Expect(annotations.EmptyState).ToHaveCountAsync(0);

        await Step(2, "On a desktop, check the first row's checkbox");
        var first = annotations.AnnotationRows.First;
        if (grid)
        {
            var checkbox = first.GetByRole(AriaRole.Checkbox);
            await checkbox.ClickAsync();
            await Expect(checkbox).ToBeCheckedAsync();
            await Because("no \"Bulk actions\" toolbar is shown");
            await Expect(annotations.BulkBar.Root).ToHaveCountAsync(0);
        }

        await Step(3, "Open the first annotation of the list");
        if (grid)
        {
            // The pinned columns lead: select, Type, Name.
            await first.GetByRole(AriaRole.Gridcell).Nth(2).ClickAsync();
        }
        else
        {
            await first.GetByRole(AriaRole.Button).ClickAsync();
        }

        await Expect(Page).ToHaveURLAsync(AnnotationDetailUrl());
        var key = Uri.UnescapeDataString(AnnotationDetailUrl().Match(Page.Url).Groups["key"].Value);
        await Expect(detail.Identity).ToHaveTextAsync(key);

        await Expect(form.ReadOnlyBadge).ToBeVisibleAsync();
        await Expect(form.Title).ToBeDisabledAsync();
        await Expect(form.Labels).ToBeDisabledAsync();
        await Expect(form.SaveButton).ToHaveCountAsync(0);
        await Expect(form.RevertButton).ToHaveCountAsync(0);
        await Expect(form.AddValueButton).ToHaveCountAsync(0);

        await Step(4, "Click \"JSON\"");
        await form.SelectModeAsync("JSON");
        await App.ExpectQueryAsync("format", "json");
        await Expect(form.Document.Content).Not.ToBeEditableAsync();
        await Expect(form.ReadOnlyBadge).ToBeVisibleAsync();

        await Step(5, "Click \"More actions\"");
        await detail.MoreActionsButton.ClickAsync();
        foreach (var item in new[] { "Show in graph", "Copy link", "Copy key" })
        {
            await Expect(detail.MenuItem(item)).ToBeVisibleAsync();
        }

        await Because("the menu has no \"Delete\"");
        await Expect(detail.MenuItem("Delete")).ToHaveCountAsync(0);
    }

    // The detail of an annotation in the list's view, …/annotations/<key>, with any query.
    [GeneratedRegex(@"/annotations/(?<key>[^/?#]+)(?:[?#].*)?$")]
    private static partial Regex AnnotationDetailUrl();
}
