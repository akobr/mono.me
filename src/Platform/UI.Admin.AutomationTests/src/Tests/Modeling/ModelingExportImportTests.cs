using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using TUnit.Assertions.Enums;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// Export and Import: the Export & Import tab of an Administrator. Exports of the target view are downloaded and read as
// zips (the kinds, at least one kind, the manifest export.json, the Git format); imports take zips the test builds in
// memory with its own new responsibilities only (a responsibility has no ancestors, so no AncestorCreated warning, and
// no template or type schema is written): Check, Import, Import now, Overwrite (the default) and Skip, force, refused
// and faulty files, the result with its summary, documents, chips and links, its restore after a reload, and the toast
// of an import that ended after the page was left.
// The tests of the class run one at a time among themselves, while the other classes go on in parallel: each starts
// view transfers (an export, a Check, an import) in the target project, and a deployed API refuses a new one with 409
// TransferLimit once the project has MaxActiveTransfers (3 by default) active (ViewTransferService.EnsureCapacityAsync,
// which counts a queued job for up to an hour); the mock has no such limit.
[Area(Area.Modeling)]
[NotInParallel(nameof(ModelingExportImportTests))]
public sealed partial class ModelingExportImportTests : PlatformTest
{
    private const string FolderFormat = "Folder of JSON files";

    // The four kinds in their order, as the cards and export.json's Include list them.
    private static readonly string[] Kinds = ["Annotations", "Schemas", "Templates", "Configurations"];

    // The model of Export_FolderOfJsonFiles_ChecksBackInUnchanged (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationKeyModel>> RoundTrips()
        => JsonModels.Read<AnnotationKeyModel>(typeof(ModelingExportImportTests), nameof(Export_FolderOfJsonFiles_ChecksBackInUnchanged));

    // The model of Export_KindsAndGitFormat_ShapeTheArchive (JsonModels).
    public static IEnumerable<TestDataRow<ExportSelectionModel>> Selections()
        => JsonModels.Read<ExportSelectionModel>(typeof(ModelingExportImportTests), nameof(Export_KindsAndGitFormat_ShapeTheArchive));

    // The model of Import_CheckThenImportNow_CreatesAnnotation (JsonModels).
    public static IEnumerable<TestDataRow<ImportedArchivesModel>> CheckedImports()
        => JsonModels.Read<ImportedArchivesModel>(typeof(ModelingExportImportTests), nameof(Import_CheckThenImportNow_CreatesAnnotation));

    // The model of Import_SkipExisting_KeepsItAfterReload (JsonModels).
    public static IEnumerable<TestDataRow<ImportedArchivesModel>> SkippingImports()
        => JsonModels.Read<ImportedArchivesModel>(typeof(ModelingExportImportTests), nameof(Import_SkipExisting_KeepsItAfterReload));

    // The model of Import_FaultyArchive_ReportsEveryProblem (JsonModels).
    public static IEnumerable<TestDataRow<FaultyImportModel>> FaultyImports()
        => JsonModels.Read<FaultyImportModel>(typeof(ModelingExportImportTests), nameof(Import_FaultyArchive_ReportsEveryProblem));

    // The model of Import_BreakingSchema_FailsUnlessForced (JsonModels).
    public static IEnumerable<TestDataRow<ImportedArchivesModel>> BreakingImports()
        => JsonModels.Read<ImportedArchivesModel>(typeof(ModelingExportImportTests), nameof(Import_BreakingSchema_FailsUnlessForced));

    // The model of Import_EndedElsewhere_ToastShowsResult (JsonModels).
    public static IEnumerable<TestDataRow<ImportedArchivesModel>> LeftImports()
        => JsonModels.Read<ImportedArchivesModel>(typeof(ModelingExportImportTests), nameof(Import_EndedElsewhere_ToastShowsResult));

    // The model of Import_OverwriteExisting_UpdatesDocument (JsonModels).
    public static IEnumerable<TestDataRow<ImportedArchivesModel>> OverwritingImports()
        => JsonModels.Read<ImportedArchivesModel>(typeof(ModelingExportImportTests), nameof(Import_OverwriteExisting_UpdatesDocument));

    // MOD-EXI-01: Export the view as a folder of JSON files and check it back in.
    // An Administrator exports every kind of the view as a folder of JSON files: the download is named after the
    // organization, project, view and UTC time, its export.json names the view and the four kinds, and it holds the
    // test's new responsibility. Checked back in, the archive writes nothing and lists no document of the test's key,
    // because an unchanged document is not listed (on the mock every document is unchanged). Another test may change a
    // deployed view between the export and the check, so only the test's key is asserted there. The key comes from the
    // JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(RoundTrips))]
    [TestCase(151)]
    [UserRole(Role.Admin)]
    public async Task Export_FolderOfJsonFiles_ChecksBackInUnchanged(AnnotationKeyModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var transfer = new ModelingExportImportPage(App, Routes);
        await Step(1, "Open the Export & Import tab");
        await transfer.OpenCardsAsync();
        foreach (var kind in Kinds)
        {
            await Expect(transfer.ExportKind(kind)).ToBeCheckedAsync();
        }

        await Expect(transfer.ExportFormat(FolderFormat)).ToBeCheckedAsync();
        await Expect(transfer.NeverIncluded).ToBeVisibleAsync();

        await Step(2, "Click \"Export\" and wait for the download");
        var export = await ExportAsync(transfer);
        await Expect(transfer.ExportStatus).ToHaveTextAsync($"{export.SuggestedFilename} was downloaded.");
        await ExpectExportNameAsync(export, git: false);

        await Step(3, "Open the zip");
        using (var zip = OpenArchive(export))
        {
            var manifest = Manifest(zip);
            await Verify(
                $"export.json names the Organization {Routes.Organization}, the Project {Routes.Project} and the View {Routes.View}",
                async () =>
                {
                    await Assert.That(manifest["Organization"]?.GetValue<string>()).IsEqualTo(Routes.Organization);
                    await Assert.That(manifest["Project"]?.GetValue<string>()).IsEqualTo(Routes.Project);
                    await Assert.That(manifest["View"]?.GetValue<string>()).IsEqualTo(Routes.View);
                });
            await ExpectIncludedAsync(manifest, Kinds);
            await Verify($"the zip holds annotations/{key}.json", async () => await Assert.That(EntryNames(zip)).Contains($"annotations/{key}.json"));
        }

        await Step(4, "Choose the downloaded zip and click \"Check\"");
        await transfer.ChooseArchiveAsync(ViewArchiveBuilder.Payload(export.SuggestedFilename, export.Content));
        await transfer.CheckAsync(export.SuggestedFilename);
        await Step(5, "Look for the new responsibility in the result");
        await Expect(transfer.LatestImportRegion).Not.ToContainTextAsync(key);
        if (Target.IsMock)
        {
            await Expect(transfer.EveryDocumentEqual).ToBeVisibleAsync();
        }
    }

    // MOD-EXI-02: Export only some kinds, require one kind, and export a Git repository.
    // Without Schemas and Configurations the export counts only annotations and templates, and the zip holds only those
    // folders besides export.json, whose Include names the two kinds. Without any kind the card asks for one and
    // disables Export. With every kind as a Git repository the name gets "-git-", and the zip is a repository
    // (.git/HEAD) without export.json. Nothing is created. The kinds of the first export and the format of the second
    // come from the JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(Selections))]
    [TestCase(153)]
    [UserRole(Role.Admin)]
    public async Task Export_KindsAndGitFormat_ShapeTheArchive(ExportSelectionModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();

        await Step(1, "Uncheck \"Schemas\" and \"Configurations\" and click \"Export\"");
        foreach (var kind in Kinds.Except(model.Kinds))
        {
            await transfer.ExportKind(kind).SetCheckedAsync(false);
        }

        var folder = await ExportAsync(transfer, AnnotationsAndTemplatesToast());
        await ExpectExportNameAsync(folder, git: false);
        await Step(2, "Open the zip");
        using (var zip = OpenArchive(folder))
        {
            await ExpectIncludedAsync(Manifest(zip), model.Kinds);
            var folders = model.Kinds.Select(kind => $"{kind.ToLowerInvariant()}/").ToArray();
            var others = EntryNames(zip).Where(name => name != "export.json").ToArray();
            await Verify(
                $"each of the {others.Length} other files of the zip is under {string.Join(" or ", folders)}",
                async () => await Assert.That(others).All(name => folders.Any(start => name.StartsWith(start, StringComparison.Ordinal))));
        }

        await Step(3, "Uncheck \"Annotations\" and \"Templates\"");
        foreach (var kind in model.Kinds)
        {
            await transfer.ExportKind(kind).SetCheckedAsync(false);
        }

        await Expect(transfer.ExportKindError).ToBeVisibleAsync();
        await Expect(transfer.ExportButton).ToBeDisabledAsync();

        await Step(4, "Check all four kinds, choose \"Git repository\" and click \"Export\"");
        foreach (var kind in Kinds)
        {
            await transfer.ExportKind(kind).SetCheckedAsync(true);
        }

        await Expect(transfer.ExportKindError).ToBeHiddenAsync();
        await transfer.ExportFormat(model.Format).CheckAsync();
        var git = await ExportAsync(transfer);
        await ExpectExportNameAsync(git, git: true);
        using (var zip = OpenArchive(git))
        {
            var names = EntryNames(zip);
            await Verify("the zip holds .git/HEAD", async () => await Assert.That(names).Contains(".git/HEAD"));
            await Verify("the zip has no export.json", async () => await Assert.That(names).DoesNotContain("export.json"));
        }
    }

    // MOD-EXI-03: Check an archive with a new annotation, then Import now.
    // A zip with a new responsibility and a file that is no document: the check would create the annotation and ignore
    // the other file, lists the annotation without a link (it does not exist yet), and offers Import now, which imports
    // the same file for real. The created annotation is linked, and its detail has the archive's title. The archive
    // comes from the JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(CheckedImports))]
    [TestCase(155)]
    [UserRole(Role.Admin)]
    public async Task Import_CheckThenImportNow_CreatesAnnotation(ImportedArchivesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var archive = model.Archives[0];
        var fileName = archive.FileName;
        var key = archive.Annotations[0].Key;

        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();
        await Step(1, "Choose the zip and click \"Check\"");
        await transfer.ChooseArchiveAsync(PayloadOf(archive));
        await transfer.CheckAsync(fileName);
        await Expect(transfer.ResultDescription(fileName)).ToHaveTextAsync($"{fileName}: 1 to create, 0 unchanged.");

        await Step(2, "Read \"Summary\"");
        await ExpectSummaryAsync(transfer, "Annotations", ["1", "0", "0", "0", "0", "0", string.Empty, string.Empty], "Annotations: 1 to create, 0 unchanged");
        await ExpectSummaryAsync(transfer, "Total", ["1", "0", "0", "0", "0", "0", "0", "1"], "Total: 1 to create, 0 unchanged, 0 excluded and 1 ignored files");

        await Step(3, "Read \"Documents\"");
        var row = transfer.DocumentRow(key);
        await Expect(transfer.DocumentRows).ToHaveCountAsync(1);
        await Expect(row.GetByText("Annotation", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row.GetByText("To create", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(transfer.DocumentLink(key)).ToHaveCountAsync(0);

        await Step(4, "Click \"Import now\" in the banner");
        await transfer.ImportNowAsync(fileName);
        await Expect(transfer.ResultDescription(fileName)).ToHaveTextAsync($"{fileName}: 1 created, 0 unchanged.");
        await Expect(row.GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(transfer.DocumentLink(key)).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Routes.Annotation(key)));

        await Step(5, "Follow the link of the new responsibility");
        await transfer.DocumentLink(key).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(key));
        await Expect(new AnnotationDetail(App, Routes).Title).ToHaveValueAsync(archive.Annotations[0].Title);
    }

    // MOD-EXI-04: Skip keeps an existing document, and the result shows again after a reload.
    // A first import creates a responsibility. A second archive with a different title for it and a new responsibility,
    // imported with Skip, creates only the new one and keeps the existing one (DocumentExists, linked). The chip
    // "Skipped 1" filters the documents to it. After a reload the result is still there, without Import now, and the
    // existing annotation still has the first title. The two archives come from the JSON model
    // (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(SkippingImports))]
    [TestCase(156)]
    [UserRole(Role.Admin)]
    public async Task Import_SkipExisting_KeepsItAfterReload(ImportedArchivesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("a", PlatformData.AnnotationPart());
        Placeholders.Set("b", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var fileA = model.Archives[0].FileName;
        var fileB = model.Archives[1].FileName;
        var existing = model.Archives[1].Annotations[0].Key;
        var added = model.Archives[1].Annotations[1].Key;

        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();
        await Step(1, "Choose the first zip and click \"Import\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[0]));
        await transfer.ImportAsync(fileA);
        await Expect(transfer.DocumentRow(existing).GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();

        await Step(2, "Choose the second zip, choose \"Skip\" and click \"Import\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[1]));
        await transfer.ExistingDocuments("Skip").CheckAsync();
        await transfer.ImportAsync(fileB);
        await Expect(transfer.ResultDescription(fileB)).ToHaveTextAsync($"{fileB}: 1 created, 0 unchanged, 1 skipped.");

        await Step(3, "Read the row of the existing responsibility");
        await ExpectSkippedAsync(transfer, existing);

        await Step(4, "Click the chip \"Skipped 1\", then \"Clear the filter\"");
        var skipped = transfer.FilterChip("Skipped 1");
        await skipped.ClickAsync();
        await Expect(skipped).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(transfer.DocumentRows).ToHaveCountAsync(1);
        await Expect(transfer.DocumentRow(existing)).ToBeVisibleAsync();
        await transfer.ClearFilterButton.ClickAsync();
        await Expect(transfer.DocumentRows).ToHaveCountAsync(2);
        await Expect(transfer.DocumentRow(added)).ToBeVisibleAsync();

        await Step(5, "Reload the page");
        await Page.ReloadAsync();
        await transfer.WaitForResultAsync(ModelingExportImportPage.ImportedTitle, fileB);
        await ExpectSkippedAsync(transfer, existing);
        await Expect(transfer.ImportNowButton).ToHaveCountAsync(0);

        await Step(6, "Follow the link of the existing responsibility");
        await transfer.DocumentLink(existing).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(existing));
        await Expect(new AnnotationDetail(App, Routes).Title).ToHaveValueAsync(model.Archives[0].Annotations[0].Title);
    }

    // MOD-EXI-05: A file that is not a zip is refused, and excluded, ignored and invalid files are reported.
    // A text named like a zip is refused at the upload ("The import failed"), after which Check and Import are enabled
    // again. A zip with a valid and an invalid annotation, a configuration and a file that is no document, checked
    // without Configurations, would create one annotation and fail the other (InvalidDocument), and counts one excluded
    // and one ignored file; the chip "Fails 1" filters to the invalid one. Nothing is written: one upload is refused,
    // the other is a dry run. The two files and the kind left out come from the JSON model
    // (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(FaultyImports))]
    [TestCase(171)]
    [UserRole(Role.Admin)]
    public async Task Import_FaultyArchive_ReportsEveryProblem(FaultyImportModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("a", PlatformData.AnnotationPart());
        Placeholders.Set("b", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var fileName = model.Archive.FileName;
        var valid = model.Archive.Annotations[0].Key;

        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();
        await Step(1, "Choose not-a-zip.zip and click \"Import\"");
        await transfer.ChooseArchiveAsync(ViewArchiveBuilder.NotAZip(model.NotAZip.Path, model.NotAZip.Text));
        await transfer.ImportButton.ClickAsync();
        await Expect(transfer.ImportFailed).ToBeVisibleAsync(new() { Timeout = ModelingExportImportPage.TransferTimeoutMs });
        if (Target.IsMock)
        {
            // A deployed API refuses it as InvalidArchive in its own words.
            await Expect(transfer.ImportRegion.GetByText("The body is not a zip archive.", new() { Exact = true })).ToBeVisibleAsync();
        }

        await Expect(transfer.CheckButton).ToBeEnabledAsync();
        await Expect(transfer.ImportButton).ToBeEnabledAsync();

        await Step(2, "Choose the zip, uncheck \"Configurations\" and click \"Check\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archive));
        await transfer.ImportKind(model.ExcludedKind).SetCheckedAsync(false);
        await transfer.CheckAsync(fileName);
        await Expect(transfer.ResultDescription(fileName)).ToHaveTextAsync($"{fileName}: 1 to create, 0 unchanged, 1 failed.");

        await Step(3, "Read \"Summary\"");
        await Expect(transfer.SummaryRow(model.ExcludedKind)).ToHaveCountAsync(0);
        await ExpectSummaryAsync(transfer, "Annotations", ["1", "0", "0", "0", "1", "0", string.Empty, string.Empty], "Annotations: 1 to create, 0 unchanged, 1 failed");
        await ExpectSummaryAsync(transfer, "Total", ["1", "0", "0", "0", "1", "0", "1", "1"], "Total: 1 to create, 0 unchanged, 1 failed, 1 excluded and 1 ignored files");

        await Step(4, "Read the row of the invalid annotation");

        // The message of an invalid document is the parser's, which differs between the mock and the API.
        var failed = transfer.DocumentRow(model.Invalid);
        await Expect(failed.GetByText("Fails", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(failed.GetByText("InvalidDocument", new() { Exact = true })).ToBeVisibleAsync();

        await Step(5, "Click the chip \"Fails 1\", then \"Clear the filter\"");
        var fails = transfer.FilterChip("Fails 1");
        await fails.ClickAsync();
        await Expect(fails).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(transfer.DocumentRows).ToHaveCountAsync(1);
        await Expect(failed).ToBeVisibleAsync();
        await transfer.ClearFilterButton.ClickAsync();
        await Expect(transfer.DocumentRows).ToHaveCountAsync(2);
        await Expect(transfer.DocumentRow(valid)).ToBeVisibleAsync();
    }

    // MOD-EXI-06: A schema that breaks a configuration fails the import unless forced.
    // An archive with an annotation, its configuration (retries 5) and an annotation schema that allows at most 1:
    // without force the schema fails (SchemaViolation) and the rest is imported, so no schema is stored. With "Store
    // schemas and configurations that break each other" a second such archive stores the schema with a SchemaViolation
    // warning (the forced configuration warns too: "Warnings 2"), and its link opens the stored schema. Only the test's
    // own keys are written. The two archives come from the JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(BreakingImports))]
    [TestCase(172)]
    [UserRole(Role.Admin)]
    public async Task Import_BreakingSchema_FailsUnlessForced(ImportedArchivesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("x", PlatformData.AnnotationPart());
        Placeholders.Set("y", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var fileX = model.Archives[0].FileName;
        var fileY = model.Archives[1].FileName;
        var refused = model.Archives[0].Annotations[0].Key;
        var forced = model.Archives[1].Annotations[0].Key;

        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();
        await Step(1, "Choose the first zip and click \"Import\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[0]));
        await transfer.ImportAsync(fileX);

        var refusedSchema = transfer.DocumentRow(refused, "Annotation schema");
        await Expect(refusedSchema.GetByText("Failed", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(refusedSchema.GetByText("SchemaViolation", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(refusedSchema).ToContainTextAsync($"The configuration of {refused} violates this schema.");
        await Expect(transfer.DocumentRow(refused, "Configuration").GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();

        await Step(2, "Check \"Store schemas and configurations that break each other\", choose the second zip and click \"Import\"");
        await transfer.ForceCheckbox.CheckAsync();
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[1]));
        await transfer.ImportAsync(fileY);

        var forcedSchema = transfer.DocumentRow(forced, "Annotation schema");
        await Expect(forcedSchema.GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();
        var warning = forcedSchema.GetByRole(AriaRole.List, new() { Name = "Warnings", Exact = true });
        await Expect(warning).ToContainTextAsync("SchemaViolation");
        await Expect(warning).ToContainTextAsync($"Force stores this schema although the configuration of {forced} violates it.");
        await Expect(transfer.FilterChip("Warnings 2")).ToBeVisibleAsync();

        await Step(3, "Follow the link of the stored schema");
        var schema = new ModelingSchemaPage(App, Routes);
        await transfer.DocumentLink(forced, "Annotation schema").ClickAsync();
        await App.ExpectAtAsync(Routes.AnnotationSchema(forced));
        await Expect(schema.Document.Content).ToContainTextAsync(MaximumOfRetries(model.Archives[1].Annotations[0].Schema!));

        await Step(4, "Open the schema of the refused responsibility");
        await schema.OpenAnnotationAsync(refused);
        await schema.Document.ExpectTextAsync(ModelingSchemaPage.StarterDocument);
        await Expect(schema.CreateButton).ToBeVisibleAsync();
    }

    // MOD-EXI-07: The toaster reports an import that ended after leaving the page.
    // The import is started and the page left for Annotations while it runs. An import the page does not show gets a
    // toast when it ends, "Imported <file>" with its counts, whose "Show the result" returns to the page with the
    // result. Had the import ended before the page was left, there would be no toast, and the test fails. The archive
    // comes from the JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(LeftImports))]
    [TestCase(173)]
    [UserRole(Role.Admin)]
    public async Task Import_EndedElsewhere_ToastShowsResult(ImportedArchivesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var archive = model.Archives[0];
        var fileName = archive.FileName;
        var key = archive.Annotations[0].Key;
        var transfer = new ModelingExportImportPage(App, Routes);
        await transfer.OpenCardsAsync();
        await Step(1, "Choose the zip, click \"Import\" and go to \"Annotations\"");
        await transfer.ChooseArchiveAsync(PayloadOf(archive));

        // The progress shows once the upload went through; the mock's job ends about 2 seconds later.
        await transfer.ImportButton.ClickAsync();
        await Expect(transfer.ImportProgress).ToBeVisibleAsync();
        await App.NavigateAsync("Annotations");
        await App.ExpectAtAsync(Routes.Annotations);
        await Expect(new AnnotationsPage(App, Routes).Filter).ToBeVisibleAsync();

        await Step(2, "Wait for the toast");
        var title = $"Imported {fileName}";
        await Expect(App.Toast(title)).ToBeVisibleAsync(new() { Timeout = ModelingExportImportPage.TransferTimeoutMs });
        await Expect(App.ToastDescriptionOf(title)).ToHaveTextAsync("1 created, 0 unchanged");
        await Expect(transfer.ToastShowResult(title)).ToBeVisibleAsync();

        await Step(3, "Click \"Show the result\"");
        await transfer.ToastShowResult(title).ClickAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));
        await transfer.WaitForResultAsync(ModelingExportImportPage.ImportedTitle, fileName);
        await Expect(transfer.DocumentRow(key).GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();
    }

    // MOD-EXI-08: Overwrite, the default, updates an existing document.
    // "Existing documents" starts with Overwrite. A first archive creates a responsibility; a second one with another
    // title for it, checked with the default, would update it: the check links the existing annotation and offers
    // Import now, whose real run updates it (had the check written, the run would find nothing to change). The detail
    // shows the second title. The two archives come from the JSON model (ModelingExportImportTests.json).
    [Test]
    [MethodDataSource(nameof(OverwritingImports))]
    [TestCase(175)]
    [UserRole(Role.Admin)]
    public async Task Import_OverwriteExisting_UpdatesDocument(ImportedArchivesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("a", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var fileA = model.Archives[0].FileName;
        var fileB = model.Archives[1].FileName;
        var key = model.Archives[1].Annotations[0].Key;

        var transfer = new ModelingExportImportPage(App, Routes);
        await Step(1, "Open the Export & Import tab");
        await transfer.OpenCardsAsync();
        await Expect(transfer.ExistingDocuments("Overwrite")).ToBeCheckedAsync();
        await Expect(transfer.ExistingDocuments("Skip")).Not.ToBeCheckedAsync();
        await Expect(transfer.OverwriteDescription).ToBeVisibleAsync();

        await Step(2, "Choose the first zip and click \"Import\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[0]));
        await transfer.ImportAsync(fileA);
        await Expect(transfer.ResultDescription(fileA)).ToHaveTextAsync($"{fileA}: 1 created, 0 unchanged.");
        await Expect(transfer.DocumentRow(key).GetByText("Created", new() { Exact = true })).ToBeVisibleAsync();

        await Step(3, "Choose the second zip, keep \"Overwrite\" and click \"Check\"");
        await transfer.ChooseArchiveAsync(PayloadOf(model.Archives[1]));
        await transfer.CheckAsync(fileB);
        await Expect(transfer.ResultDescription(fileB)).ToHaveTextAsync($"{fileB}: 1 to update, 0 unchanged.");
        await Expect(transfer.ImportNowButton).ToBeVisibleAsync();

        await Step(4, "Read \"Summary\"");
        await ExpectSummaryAsync(transfer, "Annotations", ["0", "1", "0", "0", "0", "0", string.Empty, string.Empty], "Annotations: 1 to update, 0 unchanged");
        await ExpectSummaryAsync(transfer, "Total", ["0", "1", "0", "0", "0", "0", "0", "0"], "Total: 1 to update, 0 unchanged, 0 excluded and 0 ignored files");

        await Step(5, "Read \"Documents\"");
        var row = transfer.DocumentRow(key);
        await Expect(row.GetByText("Annotation", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row.GetByText("To update", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(transfer.DocumentLink(key)).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Routes.Annotation(key)));

        await Step(6, "Click \"Import now\" in the banner");
        await transfer.ImportNowAsync(fileB);
        await Expect(transfer.ResultDescription(fileB)).ToHaveTextAsync($"{fileB}: 1 updated, 0 unchanged.");
        await Expect(row.GetByText("Updated", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(transfer.ImportNowButton).ToHaveCountAsync(0);

        await Step(7, "Follow the link of the responsibility");
        await transfer.DocumentLink(key).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(key));
        await Expect(new AnnotationDetail(App, Routes).Title).ToHaveValueAsync(model.Archives[1].Annotations[0].Title);
    }

    private static ZipArchive OpenArchive(DownloadedFile file)
    {
        return new ZipArchive(new MemoryStream(file.Content), ZipArchiveMode.Read);
    }

    private static string[] EntryNames(ZipArchive zip)
    {
        return zip.Entries.Select(entry => entry.FullName).ToArray();
    }

    // export.json of a folder export.
    private static JsonNode Manifest(ZipArchive zip)
    {
        var entry = zip.GetEntry("export.json") ?? throw new InvalidOperationException("The export has no export.json.");
        using var stream = entry.Open();
        return JsonNode.Parse(stream) ?? throw new InvalidOperationException("export.json is empty.");
    }

    // The kinds export.json's Include names, in its order.
    private static string[] Included(JsonNode manifest)
    {
        return manifest["Include"]?.AsArray().Select(kind => kind?.GetValue<string>() ?? string.Empty).ToArray() ?? [];
    }

    // The toast of an export of everything but schemas and configurations; a deployed view may have no template.
    [GeneratedRegex(@"^Exported \d+ annotations? and \d+ templates?$")]
    private static partial Regex AnnotationsAndTemplatesToast();

    // The toast of every finished export: "Exported <counts>".
    [GeneratedRegex("^Exported ")]
    private static partial Regex ExportedToast();

    // The maximum of the schema's property retries, as the editor shows it, compact or pretty-printed.
    private static Regex MaximumOfRetries(JsonObject schema)
    {
        return new Regex($"\"maximum\":\\s*{schema["properties"]!["retries"]!["maximum"]!.GetValue<int>()}\\b");
    }

    // The zip of a model's archive: each annotation with its configuration and its schema, then the other files.
    private static FilePayload PayloadOf(ImportArchive archive)
    {
        var builder = new ViewArchiveBuilder();
        foreach (var annotation in archive.Annotations)
        {
            builder.AddAnnotation(annotation.Key, new { annotation.Title });
            if (annotation.Configuration is { } configuration)
            {
                builder.AddConfiguration(annotation.Key, configuration);
            }

            if (annotation.Schema is { } schema)
            {
                builder.AddAnnotationSchema(annotation.Key, schema);
            }
        }

        foreach (var file in archive.Files ?? [])
        {
            builder.Add(file.Path, file.Text);
        }

        return builder.ToPayload(archive.FileName);
    }

    // export-<org>-<project>-<view>[-git]-<yyyyMMdd>-<HHmmss>Z.zip of the target view (UTC).
    private Task ExpectExportNameAsync(DownloadedFile export, bool git)
    {
        var start = $"export-{Routes.Organization}-{Routes.Project}-{Routes.View}{(git ? "-git" : string.Empty)}-";
        return Verify(
            $"the downloaded file \"{export.SuggestedFilename}\" is named {start}<yyyyMMdd>-<HHmmss>Z.zip",
            async () => await Assert.That(export.SuggestedFilename).Matches(new Regex($@"^{Regex.Escape(start)}\d{{8}}-\d{{6}}Z\.zip$")));
    }

    private Task ExpectIncludedAsync(JsonNode manifest, IReadOnlyList<string> kinds)
    {
        return Verify(
            $"the Include of export.json is {string.Join(", ", kinds)}",
            async () => await Assert.That(Included(manifest)).IsEquivalentTo(kinds, CollectionOrdering.Matching));
    }

    // Exports with the card's kinds and format and returns the downloaded zip, after the toast that confirms it. The
    // toast lasts about 5 seconds, so it is asserted as soon as the download starts, before the zip is read; it is the
    // one whose description is the downloaded file's name, because the toast of an export a moment before can still
    // show.
    private async Task<DownloadedFile> ExportAsync(ModelingExportImportPage transfer, Regex? toast = null)
    {
        await Expect(transfer.ExportButton).ToBeEnabledAsync();
        return await DownloadAsync(
            () => transfer.ExportButton.ClickAsync(),
            async fileName =>
            {
                var exported = App.ToastItem(fileName);
                await Expect(exported.GetByText(toast ?? ExportedToast())).ToBeVisibleAsync();
            },
            (int)ModelingExportImportPage.TransferTimeoutMs);
    }

    // The summary of a kind or of "Total": the table row's cells (the counts, Excluded files, Ignored files) from md, the
    // list's line below.
    private static async Task ExpectSummaryAsync(ModelingExportImportPage transfer, string kind, string[] cells, string line)
    {
        if (transfer.HasResultTables)
        {
            await Expect(transfer.SummaryRow(kind).GetByRole(AriaRole.Cell)).ToHaveTextAsync(cells);
        }
        else
        {
            await Expect(transfer.SummaryRow(kind)).ToHaveTextAsync(line);
        }
    }

    // The row of an annotation that Skip kept: Skipped, DocumentExists with its message, and linked.
    private static async Task ExpectSkippedAsync(ModelingExportImportPage transfer, string key)
    {
        var row = transfer.DocumentRow(key);
        await Expect(row.GetByText("Skipped", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row.GetByText("DocumentExists", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync($"The view has a different annotation {key}, and Skip keeps it.");
        await Expect(transfer.DocumentLink(key)).ToBeVisibleAsync();
    }
}
