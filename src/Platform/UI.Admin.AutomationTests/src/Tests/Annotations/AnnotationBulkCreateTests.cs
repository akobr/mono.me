using System.Globalization;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Bulk Create: the dialog "Bulk create annotations", its review and its result.
[Area(Area.Annotations)]
public sealed partial class AnnotationBulkCreateTests : PlatformTest
{
    // The model of Annotations_CreateResponsibility_AppearsInGrid (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationFilterModel>> Responsibilities()
        => JsonModels.Read<AnnotationFilterModel>(typeof(AnnotationBulkCreateTests), nameof(Annotations_CreateResponsibility_AppearsInGrid));

    // The model of BulkCreate_CompactLines_CreatesMissingAncestors (JsonModels).
    public static IEnumerable<TestDataRow<BulkCreateLinesModel>> CompactLines()
        => JsonModels.Read<BulkCreateLinesModel>(typeof(AnnotationBulkCreateTests), nameof(BulkCreate_CompactLines_CreatesMissingAncestors));

    // The model of BulkCreate_ReviewProblems_BlockUntilRemoved (JsonModels).
    public static IEnumerable<TestDataRow<BulkCreateReviewModel>> ReviewProblems()
        => JsonModels.Read<BulkCreateReviewModel>(typeof(AnnotationBulkCreateTests), nameof(BulkCreate_ReviewProblems_BlockUntilRemoved));

    // The model of BulkCreate_DeletedKey_OffersRestore (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationFilterModel>> DeletedKeys()
        => JsonModels.Read<AnnotationFilterModel>(typeof(AnnotationBulkCreateTests), nameof(BulkCreate_DeletedKey_OffersRestore));

    // ANN-BLK-01: Bulk create a responsibility and find it in the grid.
    // The loaded page shows the grid (the list on a phone) and the filter. Bulk create (the toolbar on a wide screen,
    // the command palette on a phone) creates a new responsibility, whose result replaces the form without a toast; the
    // grid filtered by its key shows it, and its detail, opened by the URL, names it. Both are virtualized, so the test
    // looks at the filtered result only. The key and its filter come from the JSON model
    // (AnnotationBulkCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Responsibilities))]
    [Elementary]
    [TestCase(2)]
    [UserRole(Role.Editor)]
    public async Task Annotations_CreateResponsibility_AppearsInGrid(AnnotationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the Annotations page");
        await annotations.OpenAsync();

        // An empty view (a fresh local target) shows its empty state instead of the grid.
        var items = Page.ViewportSize is { Width: < AnnotationsPage.GridWidth } ? annotations.AnnotationList : annotations.AnnotationGrid;
        await Expect(items.Or(annotations.EmptyState)).ToBeVisibleAsync();
        await Expect(annotations.Filter).ToBeVisibleAsync();

        await Step(2, "Click \"Bulk create\"");
        var bulkCreate = await annotations.OpenBulkCreateAsync();
        await Expect(bulkCreate.Keys).ToBeVisibleAsync();

        await Step(3, "Type the new key into \"Keys\"");
        await bulkCreate.EnterKeysAsync(key);
        await Expect(bulkCreate.Summary).ToHaveTextAsync("1 new");
        await Expect(bulkCreate.ReviewRow(key)).ToContainTextAsync("New");

        await Step(4, "Click \"Create 1 annotation\"");
        await bulkCreate.CreateAsync(1);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
        await Because("the result replaces the form");
        await Expect(bulkCreate.Keys).ToHaveCountAsync(0);
        await Because("no toast is shown");
        await App.ExpectNoToastAsync();

        await Step(5, "Click \"Done\"");
        await bulkCreate.CloseAsync();

        await Step(6, "Filter the annotations by the key");
        await annotations.FilterAsync(model.Filter);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();

        await Step(7, "Open the annotation's page");
        var detail = new AnnotationDetail(App, Routes);
        await detail.OpenAsync(key);
        await Expect(detail.Identity).ToHaveTextAsync(key);
    }

    // ANN-BLK-02: Compact lines create their missing ancestors.
    // A typed execution and a compact line (two parts, a usage) are reviewed as two new keys with five missing
    // ancestors; the result lists all seven, the list's keys "From the list" and the rest "Missing ancestor", and
    // "Create more" empties the input for the next list. The subject's filter then counts the five keys of the subject,
    // whose list the output model observes, and a bulk-created key has no title and no time zone of its own. The two
    // lines and the filter come from the JSON model (AnnotationBulkCreateTests.json).
    [Test]
    [MethodDataSource(nameof(CompactLines))]
    [TestCase(18)]
    [UserRole(Role.Editor)]
    public async Task BulkCreate_CompactLines_CreatesMissingAncestors(BulkCreateLinesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        Placeholders.Set("r2", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var execution = model.Execution;
        var compact = model.CompactLine;
        var usage = $"{PlatformData.Usage}.{compact}";
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the Annotations page and click \"Bulk create\"");
        await annotations.OpenAsync();

        var bulkCreate = await annotations.OpenBulkCreateAsync();
        await Expect(bulkCreate.Root).ToHaveAccessibleDescriptionAsync($"In {Routes.Organization}/{Routes.Project}, view {Routes.View}.");

        await Step(2, "Type an execution key and a short line into \"Keys\"");
        await bulkCreate.EnterKeysAsync(execution, compact);
        await Expect(bulkCreate.Summary).ToHaveTextAsync("2 new · 5 missing ancestors");
        var line = bulkCreate.ReviewLine(2);
        await Expect(line.GetByText(usage, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(line.GetByText(compact, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(line).ToContainTextAsync("New");

        await Step(3, "Click \"Create 2 annotations\"");
        await bulkCreate.CreateAsync(2);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 7 annotations: 2 from the list and 5 missing ancestors.");

        await Step(4, "Look at the list of created annotations");
        await Expect(bulkCreate.CreatedRow(execution)).ToContainTextAsync("From the list");
        await Expect(bulkCreate.CreatedRow(usage)).ToContainTextAsync("From the list");
        string[] ancestors =
        [
            PlatformData.AncestorKey(execution, PlatformData.Usage),
            PlatformData.AncestorKey(execution, PlatformData.Context),
            PlatformData.AncestorKey(execution, PlatformData.Responsibility),
            PlatformData.AncestorKey(usage, PlatformData.Responsibility),
            PlatformData.AncestorKey(execution, PlatformData.Subject),
        ];
        foreach (var ancestor in ancestors)
        {
            await Expect(bulkCreate.CreatedRow(ancestor)).ToContainTextAsync("Missing ancestor");
        }

        // Seven created keys and the header row.
        await Expect(bulkCreate.CreatedAnnotations.GetByRole(AriaRole.Row)).ToHaveCountAsync(8);

        await Step(5, "Click \"Create more\"");
        await bulkCreate.CreateMoreButton.ClickAsync();
        await Expect(bulkCreate.Result).ToBeHiddenAsync();
        await Expect(bulkCreate.Keys).ToHaveValueAsync(string.Empty);
        await Expect(bulkCreate.Keys).ToBeFocusedAsync();

        await Step(6, "Click \"Cancel\" and filter by the subject");
        await bulkCreate.CancelAsync();
        await annotations.WaitForCatalogAsync();
        await annotations.FilterAsync(model.Filter);
        await Because("the filter shows the 5 annotations of the subject");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(5));

        // The grid, or on a phone the list, as the page shows it.
        var items = Page.ViewportSize is { Width: < AnnotationsPage.GridWidth } ? annotations.AnnotationList : annotations.AnnotationGrid;
        await ObserveAsync("annotations", items);

        await Step(7, "Open the execution's page");
        var detail = new AnnotationDetail(App, Routes);
        await detail.OpenAsync(execution);
        await Expect(detail.Identity).ToHaveTextAsync(execution);
        await Expect(detail.Title).ToHaveValueAsync(string.Empty);
        await Because("the time zone is the browser's time zone");
        await Expect(detail.TimeZoneButton).ToHaveTextAsync(BrowserTimeZone());
    }

    // ANN-BLK-03: Review marks existing, duplicate and invalid lines and enforces the limit.
    // 1,001 lines exceed the limit of 1,000 and disable the create. A list with an existing key, a repeated key and five
    // invalid lines is reviewed line by line, each invalid one with its problem; it cannot be created until "Remove
    // invalid lines" leaves the three valid lines, and then only the new key is written, the existing and the repeated
    // ones counted in the result's description. The number of lines, the keys and the invalid lines come from the JSON
    // model (AnnotationBulkCreateTests.json).
    [Test]
    [MethodDataSource(nameof(ReviewProblems))]
    [TestCase(64)]
    [UserRole(Role.Editor)]
    public async Task BulkCreate_ReviewProblems_BlockUntilRemoved(BulkCreateReviewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("a", PlatformData.AnnotationPart());
        Placeholders.Set("b", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var existing = model.Existing;
        var created = model.Created;
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(existing);
        await annotations.WaitForCatalogAsync();

        await Step(1, "Open \"Bulk create\" and enter 1,001 keys");
        var bulkCreate = await annotations.OpenBulkCreateAsync();
        var tooMany = Enumerable.Range(1, model.TooManyKeys).Select(index => string.Create(CultureInfo.InvariantCulture, $"{created}-{index}")).ToArray();
        await bulkCreate.EnterKeysAsync(tooMany);
        await Expect(bulkCreate.KeysError).ToHaveTextAsync(string.Create(CultureInfo.InvariantCulture, $"At most 1,000 keys at once; the list has {model.TooManyKeys:N0}."));
        await Expect(bulkCreate.CreateButton(model.TooManyKeys)).ToBeDisabledAsync();

        await Step(2, "Replace the keys with eight lines");
        await bulkCreate.EnterKeysAsync([existing, created, created, .. model.Invalid]);
        await Expect(bulkCreate.Summary).ToHaveTextAsync($"1 new · 1 already exists · 1 duplicate · {model.Invalid.Length} invalid");

        await Step(3, "Look at the review of each line");
        await Expect(bulkCreate.ReviewLine(1)).ToContainTextAsync("Exists");
        await Expect(bulkCreate.ReviewLine(2)).ToContainTextAsync("New");
        await Expect(bulkCreate.ReviewLine(3)).ToContainTextAsync("Duplicate");
        string[] problems =
        [
            "An Execution key has 4 parts: exe.subject.responsibility.context",
            "Has an empty part: two dots in a row, or a dot at the start or the end.",
            "Contains \"/\", which a name cannot hold.",
            "Contains a tab: cells copied from a spreadsheet? Join them with dots.",
            "Has 5 parts: a line without a type code has at most 4 (subject.responsibility.context.unit).",
        ];
        for (var index = 0; index < problems.Length; index++)
        {
            var invalid = bulkCreate.ReviewLine(index + 4);
            await Expect(invalid).ToContainTextAsync("Invalid");
            await Expect(invalid).ToContainTextAsync(problems[index]);
        }

        await Step(4, "Look at the dialog's footer");
        await Expect(bulkCreate.CreateButton(1)).ToBeDisabledAsync();
        await Expect(bulkCreate.RemoveInvalidLinesButton).ToBeVisibleAsync();

        await Step(5, "Click \"Remove invalid lines\"");
        await bulkCreate.RemoveInvalidLinesButton.ClickAsync();
        await Because("only the three valid lines remain in \"Keys\"");
        await Expect(bulkCreate.Keys).ToHaveValueAsync(string.Join('\n', existing, created, created));
        await Expect(bulkCreate.Summary).ToHaveTextAsync("1 new · 1 already exists · 1 duplicate");
        await Expect(bulkCreate.RemoveInvalidLinesButton).ToBeHiddenAsync();

        await Step(6, "Click \"Create 1 annotation\"");
        await bulkCreate.CreateAsync(1);
        await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
        await Expect(bulkCreate.ResultDescription).ToHaveTextAsync("1 key already existed and was skipped. 1 repeated line was left out.");
        await Expect(bulkCreate.CreatedRow(created)).ToContainTextAsync("From the list");
    }

    // ANN-BLK-04: Bulk create over a deleted key offers Restore.
    // A deleted key is not in the catalog, so the review counts it as new; the create looks it up first and asks
    // "Deleted annotations". Cancel writes nothing (only the lookup was sent) and keeps the list; Restore brings the key
    // back instead of creating it, which the result says, the grid lists, and the key's history records. The key and its
    // filter come from the JSON model (AnnotationBulkCreateTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedKeys))]
    [TestCase(67)]
    [UserRole(Role.Editor)]
    public async Task BulkCreate_DeletedKey_OffersRestore(AnnotationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;
        await InstallRequestRecorderAsync();
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        var user = await App.SignedInNameAsync();
        await annotations.BulkCreateAsync(key);

        var detail = new AnnotationDetail(App, Routes);
        await detail.OpenAsync(key);
        await Expect(detail.Identity).ToHaveTextAsync(key);
        await detail.DeleteAsync(key);

        await Step(1, "Open \"Bulk create\" and enter the deleted key");
        var bulkCreate = await annotations.OpenBulkCreateAsync();
        await bulkCreate.EnterKeysAsync(key);
        await Expect(bulkCreate.Summary).ToHaveTextAsync("1 new");
        await Expect(bulkCreate.ReviewRow(key)).ToContainTextAsync("New");

        await Step(2, "Click \"Create 1 annotation\"");
        await ClearRecordedRequestsAsync();
        var deleted = await bulkCreate.CreateOverDeletedAsync(1);
        await Because("the key is listed as deleted by the signed-in user");
        await Expect(deleted.Item(key)).ToContainTextAsync(new Regex($@"Deleted .+ by\s+{Regex.Escape(user)}"));
        await Expect(deleted.CancelButton).ToBeVisibleAsync();
        await Expect(deleted.CreateNewButton).ToBeVisibleAsync();
        await Expect(deleted.Button(DeletedKeysDialog.RestoreLabel)).ToBeVisibleAsync();

        await Step(3, "Click \"Cancel\"");
        await deleted.CancelAsync();
        await Expect(bulkCreate.Keys).ToHaveValueAsync(key);
        await Expect(bulkCreate.CreateButton(1)).ToBeVisibleAsync();
        await ExpectRequestAsync(IsDeletedKeyLookup, "the lookup of deleted keys (POST …/annotations/deleted/lookup)");
        await ExpectNoRequestAsync(request => IsBulkCreate(request) || IsDeletedKeyRestore(request), "a bulk create (…/annotations/simple) or a restore (…/annotations/deleted/restore) after Cancel");

        await Step(4, "Click \"Create 1 annotation\" again, then \"Restore\"");
        deleted = await bulkCreate.CreateOverDeletedAsync(1);
        await deleted.RestoreAsync(DeletedKeysDialog.RestoreLabel);
        await Expect(bulkCreate.Result).ToHaveTextAsync("No annotations were created.");
        await Expect(bulkCreate.ResultDescription).ToHaveTextAsync("1 deleted annotation was restored.");

        await Step(5, "Click \"Done\" and filter by the key");
        await bulkCreate.CloseAsync();
        await annotations.FilterAsync(model.Filter);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();

        await Step(6, "Open the key's history");
        var history = new AnnotationHistory(App);
        await App.GotoAsync(Routes.AnnotationHistory(key));
        await history.WaitForEntryAsync(Routes.AnnotationHistory(key), "Restored");
        await Because("the history also records the deletion");
        await Expect(AnnotationHistory.ActionBadge(history.Region, "Deleted")).ToBeVisibleAsync();
    }

    // The placeholder of an empty time zone, "Browser time zone (<zone>)": the zone of the browser differs by profile.
    [GeneratedRegex(@"^Browser time zone \(")]
    private static partial Regex BrowserTimeZone();
}
