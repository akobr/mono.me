using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Delete and Restore: the soft deletion from the detail with its descendants and Undo, the detail of a deleted key
// with its banner and its two restores, and a key that does not exist.
[Area(Area.Annotations)]
public sealed partial class AnnotationDeleteTests : PlatformTest
{
    // A date as the app writes it by default, yyyy-mm-dd.
    private const string DatePattern = @"\d{4}-\d{2}-\d{2}";

    // The model of AnnotationDelete_WithDescendants_UndoRestores (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationFilterModel>> Descendants()
        => JsonModels.Read<AnnotationFilterModel>(typeof(AnnotationDeleteTests), nameof(AnnotationDelete_WithDescendants_UndoRestores));

    // The model of AnnotationDelete_DeletedDetail_RestoresFromBanner (JsonModels).
    public static IEnumerable<TestDataRow<DeletedContextModel>> DeletedContexts()
        => JsonModels.Read<DeletedContextModel>(typeof(AnnotationDeleteTests), nameof(AnnotationDelete_DeletedDetail_RestoresFromBanner));

    // ANN-DEL-01: Delete from the detail with descendants, then Undo.
    // An execution's responsibility has two descendants (the usage and the execution), which its Delete confirms and
    // deletes with it; the toast says so with the date until which it can be restored, and the responsibility's filter
    // finds nothing. Undo within the toast's 10 seconds restores all three and reopens the detail, and the history
    // records the deletion and the restore. The execution and the responsibility's filter come from the JSON model
    // (AnnotationDeleteTests.json).
    [Test]
    [MethodDataSource(nameof(Descendants))]
    [TestCase(220)]
    [UserRole(Role.Editor)]
    public async Task AnnotationDelete_WithDescendants_UndoRestores(AnnotationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var execution = model.Key;
        var responsibility = PlatformData.AncestorKey(execution, PlatformData.Responsibility);
        var usage = PlatformData.AncestorKey(execution, PlatformData.Usage);
        var filter = model.Filter;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var history = new AnnotationHistory(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(execution);
        await annotations.WaitForCatalogAsync();

        await Step(1, "Open the responsibility, choose \"Delete\" in \"More actions\"");

        // The confirmation counts the descendants in the loaded catalog: its exact count shows once it loaded.
        await detail.OpenFormAsync(responsibility);
        await Expect(detail.RelationsBlock.GetByRole(AriaRole.Link, new() { Name = "All descendants (2)", Exact = true })).ToBeVisibleAsync();

        await detail.MoreActionsAsync("Delete");
        var confirm = detail.DeleteDialog(responsibility);
        await confirm.ExpectOpenAsync();
        await Expect(confirm.Description).ToHaveTextAsync(
            $"{responsibility} and its 2 descendants move to Deleted, with their configuration. You can restore them from Deleted for 90 days.");
        await Expect(confirm.CancelButton).ToBeVisibleAsync();
        await Expect(confirm.Button("Delete")).ToBeVisibleAsync();

        await Step(2, "Click \"Delete\"");
        var deleted = $"{responsibility} deleted";
        await confirm.ConfirmAsync("Delete");
        await Expect(App.Toast(deleted)).ToBeVisibleAsync();
        await Because("the toast names the 2 descendants and the last day to restore them");
        await Expect(App.ToastItem(deleted)).ToContainTextAsync(DeletionDescription());
        await Expect(App.ToastAction(deleted, "Undo")).ToBeVisibleAsync();
        await App.ExpectAtAsync(Routes.Annotations);

        await Step(3, "Filter by the responsibility");
        await annotations.FilterAsync(filter);
        await Expect(annotations.NoMatchingAnnotations).ToBeVisibleAsync();

        await Step(4, "Click \"Undo\" in the toast");
        await App.ToastAction(deleted, "Undo").ClickAsync();
        await Expect(App.Toast($"{responsibility} restored")).ToBeVisibleAsync();
        await App.ExpectAtAsync(Routes.Annotation(responsibility));
        await Expect(detail.Identity).ToHaveTextAsync(responsibility);

        await Step(5, "Close the page and filter by the responsibility");
        await detail.CloseAsync();
        await annotations.FilterAsync(filter);
        await Expect(annotations.AnnotationRows).ToHaveCountAsync(3);
        foreach (var key in new[] { responsibility, usage, execution })
        {
            await Expect(annotations.Item(key)).ToBeVisibleAsync();
        }

        await Step(6, "Open the responsibility's history");
        await App.GotoAsync(Routes.AnnotationHistory(responsibility));
        await history.WaitForEntryAsync(Routes.AnnotationHistory(responsibility), "Restored");
        await Because("the history also records the deletion");
        await Expect(AnnotationHistory.ActionBadge(history.Region, "Deleted")).ToBeVisibleAsync();
    }

    // ANN-DEL-02: A deleted key's detail shows the banner and restores with or without descendants.
    // A subject deleted with its context opens with the badge Deleted and the banner of its deletion (who, with how many
    // descendants, until when), without the tabs and without Delete; its context's banner names the subject it went
    // with. Restoring the subject without descendants leaves the context deleted as a root of its own, which Restore then
    // brings back. A key that never existed is not found. The context and that key come from the JSON model
    // (AnnotationDeleteTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedContexts))]
    [TestCase(222)]
    [UserRole(Role.Editor)]
    public async Task AnnotationDelete_DeletedDetail_RestoresFromBanner(DeletedContextModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var context = model.Context;
        var subject = PlatformData.AncestorKey(context, PlatformData.Subject);
        var missing = model.Missing;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var banner = new DeletedAnnotationBanner(App);
        await annotations.OpenAsync();
        var user = Regex.Escape(await App.SignedInNameAsync());
        await annotations.BulkCreateAsync(context);
        await detail.OpenFormAsync(subject);
        await detail.DeleteAsync(subject);

        await Step(1, "Open the deleted subject's page");
        await detail.OpenAsync(subject);
        await banner.WaitForAsync();
        await Expect(banner.Title(subject)).ToBeVisibleAsync();
        await Expect(detail.DeletedBadge).ToBeVisibleAsync();
        await Because("the banner says who deleted it, with 1 descendant, and when it is purged");
        await Expect(banner.Description).ToHaveTextAsync(
            new Regex($@"^\s*Deleted on {DatePattern} by {user}\s+with 1 descendant\.\s+Purged automatically on {DatePattern}\.\s*$"));
        await Expect(detail.AnnotationTabLink).ToHaveCountAsync(0);
        await Expect(detail.HistoryTabLink).ToHaveCountAsync(0);
        await detail.MoreActionsButton.ClickAsync();
        await Expect(detail.MenuItem("Copy link")).ToBeVisibleAsync();
        await Because("\"More actions\" has no \"Delete\"");
        await Expect(detail.MenuItem("Delete")).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(detail.MenuItem("Copy link")).ToHaveCountAsync(0);

        await Step(2, "Open the deleted context's page");
        await detail.OpenAsync(context);
        await banner.WaitForAsync();
        await Expect(banner.Title(context)).ToBeVisibleAsync();
        await Expect(banner.Description).ToHaveTextAsync(
            new Regex($@"^\s*Deleted on {DatePattern} by {user}\s+together with {Regex.Escape(subject)}\.\s+Purged automatically on {DatePattern}\.\s*$"));

        await Step(3, "Open the subject and choose \"Restore without descendants\"");
        await detail.OpenAsync(subject);
        await banner.WaitForAsync();
        await Expect(banner.Title(subject)).ToBeVisibleAsync();
        await banner.RestoreWithoutDescendantsAsync(subject);
        await Expect(detail.Identity).ToHaveTextAsync(subject);

        await Step(4, "Open the context's page again");
        await detail.OpenAsync(context);
        await banner.WaitForAsync();
        await Expect(banner.Title(context)).ToBeVisibleAsync();
        await Expect(banner.Description).Not.ToContainTextAsync("together with");
        await Expect(banner.Description).ToHaveTextAsync(new Regex($@"^\s*Deleted on {DatePattern} by {user}\.\s+Purged automatically on {DatePattern}\.\s*$"));

        await Step(5, "Click \"Restore\"");
        await banner.RestoreAsync(context);
        await Expect(detail.Identity).ToHaveTextAsync(context);

        await Step(6, "Open the page of a key that does not exist");
        await detail.OpenAsync(missing);
        await Expect(detail.NotFound).ToBeVisibleAsync();
        await Expect(detail.NotFoundDescription(missing)).ToBeVisibleAsync();
    }

    // The description of a detail's delete with two descendants.
    [GeneratedRegex(@"With 2 descendants\. Restorable from Deleted until \d{4}-\d{2}-\d{2}\.")]
    private static partial Regex DeletionDescription();
}
