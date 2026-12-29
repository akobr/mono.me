using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// Tabs and Access: the tab shell of Modeling (path tabs, manual keyboard activation, browser Back), the redirects of the
// old URLs of the merged pages, the read-only tabs of a Reader, the Administrator locks of a Reader and of a
// Contributor, the remembered tab and the Discard changes? guard of a dirty editor.
[Area(Area.Modeling)]
public sealed class ModelingTabsTests : PlatformTest
{
    // The model of Modeling_OldUrls_RedirectToModelingTabs (JsonModels).
    public static IEnumerable<TestDataRow<UnknownTypeModel>> UnknownTypes()
        => JsonModels.Read<UnknownTypeModel>(typeof(ModelingTabsTests), nameof(Modeling_OldUrls_RedirectToModelingTabs));

    // The model of Modeling_Contributor_GetsNoAdministratorFeatures (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationKeyModel>> DeletedSubjects()
        => JsonModels.Read<AnnotationKeyModel>(typeof(ModelingTabsTests), nameof(Modeling_Contributor_GetsNoAdministratorFeatures));

    // The model of Modeling_LeaveDirtySchemaEditor_AsksToDiscard (JsonModels).
    public static IEnumerable<TestDataRow<SchemaDraftModel>> Drafts()
        => JsonModels.Read<SchemaDraftModel>(typeof(ModelingTabsTests), nameof(Modeling_LeaveDirtySchemaEditor_AsksToDiscard));

    // MOD-TAB-01: Modeling opens on Schemas and every tab opens its own page.
    // The plain …/modeling opens Schemas, and an Administrator gets the five tabs in their order. Each click opens its
    // tab's page, browser Back returns to the tab before, and the arrow keys only move the focus until Enter opens the
    // focused tab (manual activation), which keeps the focus. Compare views is not clicked: a project with one view
    // disables it (MOD-CMP-01).
    [Test]
    [TestCase(14)]
    [NoInputModel("It only opens the tabs of Modeling by clicks, browser Back and the keyboard, and looks at their pages.")]
    [UserRole(Role.Admin)]
    public async Task Modeling_OpenTabs_EachTabOpensItsPage()
    {
        var modeling = new ModelingPage(App, Routes);
        var schemas = new ModelingSchemaPage(App, Routes);
        var exportImport = new ModelingExportImportPage(App, Routes);
        var deleted = new ModelingDeletedPage(App, Routes);

        await Step(1, "Open Modeling");
        await App.GotoAsync(Routes.Modeling);
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));
        await Expect(schemas.SchemaListSection("Type schemas")).ToBeVisibleAsync();
        await modeling.ExpectSelectedAsync("Schemas");
        await Step(2, "Read the tabs of the Modeling toolbar");
        await Expect(modeling.HeaderTabs).ToHaveTextAsync(["Schemas", "Templates", "Export & Import", "Deleted", "Compare views"]);

        await Step(3, "Click the tab \"Templates\"");
        await modeling.SelectTabAsync("Templates");
        await App.ExpectAtAsync(Routes.ModelingTab("templates"));

        await Step(4, "Click the tab \"Export & Import\"");
        await modeling.SelectTabAsync("Export & Import");
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));
        await Expect(exportImport.ExportRegion).ToBeVisibleAsync();
        await Expect(exportImport.ImportRegion).ToBeVisibleAsync();

        await Step(5, "Click the tab \"Deleted\"");
        await modeling.SelectTabAsync("Deleted");
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await Expect(deleted.ShowCascaded).ToBeVisibleAsync();

        await Step(6, "Click the tab \"Schemas\", then go Back");
        await modeling.SelectTabAsync("Schemas");
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));
        await Page.GoBackAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await modeling.ExpectSelectedAsync("Deleted");

        await Step(7, "Focus the tab \"Deleted\" and press ArrowLeft");
        await modeling.Tab("Deleted").FocusAsync();
        await Page.Keyboard.PressAsync("ArrowLeft");
        await Expect(modeling.Tab("Export & Import")).ToBeFocusedAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await modeling.ExpectSelectedAsync("Deleted");

        await Step(8, "Press Enter");
        await Page.Keyboard.PressAsync("Enter");
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));
        await modeling.ExpectSelectedAsync("Export & Import");
        await Expect(modeling.Tab("Export & Import")).ToBeFocusedAsync();
    }

    // MOD-TAB-02: Old URLs of the merged pages redirect to their Modeling tabs.
    // Every old page of a view (…/schemas, /templates, /export-import, /deleted and /compare) opens its tab of Modeling
    // with the rest of the path and the query, each by a fresh page load; the export and the import show their tab to
    // an Administrator and their lock to a Contributor. A template of a type code the app does not know says so; the code
    // comes from the JSON model (ModelingTabsTests.json).
    [Test]
    [MethodDataSource(nameof(UnknownTypes))]
    [TestCase(40)]
    [UserRole(Role.Editor)]
    public async Task Modeling_OldUrls_RedirectToModelingTabs(UnknownTypeModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var modeling = new ModelingPage(App, Routes);
        var schemas = new ModelingSchemaPage(App, Routes);
        var templates = new ModelingTemplatePage(App, Routes);
        var deleted = new ModelingDeletedPage(App, Routes);
        var exportImport = new ModelingExportImportPage(App, Routes);

        await Step(1, "Open the old Schemas page");
        await App.GotoAsync(Routes.OldViewPage("schemas"));
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));
        await modeling.ExpectSelectedAsync("Schemas");
        await Expect(schemas.SchemaListSection("Type schemas")).ToBeVisibleAsync();

        await Step(2, "Open the old template page of the responsibility type");

        // A detail is full screen on a phone and hides the navbar and the tabs, so these two wait for the detail only.
        await App.GotoAsync(Routes.OldViewPage("templates", "rst"));
        await App.ExpectAtAsync(Routes.Template("rst"));
        await Expect(templates.Panel.Root).ToBeVisibleAsync();

        await Step(3, "Open the old versions of the responsibility type schema");
        await App.GotoAsync(AppRoutes.WithQuery(Routes.OldViewPage("schemas", "type/rst"), ("tab", "versions")));
        await App.ExpectAtAsync(Routes.TypeSchema("rst"));
        await App.ExpectQueryAsync("tab", "versions");
        await Expect(schemas.Panel.Root).ToBeVisibleAsync();
        await Expect(schemas.VersionsTab).ToHaveAttributeAsync("aria-selected", "true");

        await Step(4, "Open the old Deleted page");
        await App.GotoAsync(Routes.OldViewPage("deleted"));
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await App.ExpectQueryAsync("cascaded", null);
        await modeling.ExpectSelectedAsync("Deleted");
        await Expect(deleted.ShowCascaded).Not.ToBeCheckedAsync();

        await Step(5, "Open the old Deleted page with Show cascaded");
        await App.GotoAsync(AppRoutes.WithQuery(Routes.OldViewPage("deleted"), ("cascaded", "1")));
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await App.ExpectQueryAsync("cascaded", "1");
        await Expect(deleted.ShowCascaded).ToBeCheckedAsync();

        await Step(6, "Open the old Export & Import page");
        await App.GotoAsync(Routes.OldViewPage("export-import"));
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));

        // The leased editor's roles in Users:Pool: an Administrator or Owner sees Export & Import.
        if (AdminUser.IsSatisfiedBy(User))
        {
            await modeling.ExpectSelectedAsync("Export & Import");
        }
        else
        {
            await Expect(exportImport.AdministratorsOnly).ToBeVisibleAsync();
        }

        await Step(7, "Open the old Compare page");

        // Selected also where it is disabled: a project with one view.
        await App.GotoAsync(Routes.OldViewPage("compare"));
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("compare"));
        await modeling.ExpectSelectedAsync("Compare views");

        await Step(8, "Open the template of an unknown type");
        await App.GotoAsync(Routes.Template(model.UnknownType));
        await Expect(templates.UnknownType).ToBeVisibleAsync();
    }

    // MOD-TAB-03: A Reader browses Modeling read-only, with the Administrators only lock on Export & Import.
    // A Reader opens Modeling on Schemas with the four tabs of a Contributor and without New schema. The execution
    // schema is either "No schema" without Create or its document, read-only with the badge "Read-only" and without
    // Save, Revert or Delete; either state is read-only, so the check holds on any target. The execution template is
    // either "No execution template" without Create template or its document, read-only and without Save,
    // Revert or Delete. Export & Import shows "Administrators only" under the four tabs with none selected; Deleted has
    // Show cascaded, and on a target with deletions no selection and a row's menu with only its details (the mock's
    // Reader project has none, so there the rows are covered by the admin UI's own tests); Compare views opens
    // selected, with its key picker.
    [Test]
    [TestCase(42)]
    [NoInputModel("It only opens the tabs and two details of Modeling as a Reader and looks at what they offer.")]
    [UserRole(Role.Reader)]
    public async Task Modeling_Reader_BrowsesReadOnly()
    {
        var modeling = new ModelingPage(App, Routes);
        var schemas = new ModelingSchemaPage(App, Routes);
        var templates = new ModelingTemplatePage(App, Routes);
        var exportImport = new ModelingExportImportPage(App, Routes);
        var deleted = new ModelingDeletedPage(App, Routes);
        var compare = new ModelingComparePage(App, Routes);
        string[] readerTabs = ["Schemas", "Templates", "Deleted", "Compare views"];

        await Step(1, "Open Modeling");
        await App.GotoAsync(Routes.Modeling);
        await App.WaitForReadyAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));
        await modeling.ExpectSelectedAsync("Schemas");
        await Expect(modeling.HeaderTabs).ToHaveTextAsync(readerTabs);
        await Expect(schemas.SchemaListSection("Type schemas")).ToBeVisibleAsync();
        await Expect(schemas.NewSchemaButton).ToHaveCountAsync(0);

        // The lock that closed the whole of Modeling below Contributor until 424-272.
        await Expect(Page.GetByText("Contributors only", new() { Exact = true })).ToHaveCountAsync(0);

        await Step("Open the execution type schema");

        // Every type has a schema detail, so this step checks a read-only state on any target, whether the schema
        // exists or not; the mock's northwind/portal has the execution schema.
        await schemas.OpenTypeAsync("exe");
        await Expect(schemas.CreateButton).ToHaveCountAsync(0);
        await Expect(schemas.SaveButton).ToHaveCountAsync(0);
        await Expect(schemas.RevertButton).ToHaveCountAsync(0);
        await Expect(schemas.DeleteButton).ToHaveCountAsync(0);
        if (await schemas.NoSchema.IsVisibleAsync())
        {
            await Expect(schemas.Document.Content).ToHaveCountAsync(0);
        }
        else
        {
            await Expect(schemas.ReadOnlyBadge).ToBeVisibleAsync();
            await Expect(schemas.Document.Content).Not.ToBeEditableAsync();
        }

        await Step(2, "Open the execution template");

        // A deployed Reader project may have no execution template; the mock's northwind/portal has one.
        await templates.OpenAsync("exe");
        if (await templates.NoTemplate.IsVisibleAsync())
        {
            await Expect(templates.CreateTemplateButton).ToHaveCountAsync(0);
            TestContext.Current?.Output.WriteLine("The target has no execution template: its read-only document was not checked.");
        }
        else
        {
            await Expect(templates.ReadOnlyBadge).ToBeVisibleAsync();
            await Expect(templates.Document.Content).Not.ToBeEditableAsync();
            await Expect(templates.SaveButton).ToHaveCountAsync(0);
            await Expect(templates.RevertButton).ToHaveCountAsync(0);
            await Expect(templates.DeleteButton).ToHaveCountAsync(0);
        }

        await Step(3, "Open the Export & Import tab");
        await exportImport.OpenAsync();
        await Expect(exportImport.AdministratorsOnly).ToBeVisibleAsync();
        await Expect(exportImport.AdministratorsOnlyDescription).ToBeVisibleAsync();
        await Expect(modeling.HeaderTabs).ToHaveTextAsync(readerTabs);
        await Expect(modeling.SelectedTabs).ToHaveCountAsync(0);
        await Expect(exportImport.ExportRegion).ToHaveCountAsync(0);
        await Expect(exportImport.ImportRegion).ToHaveCountAsync(0);

        await Step(4, "Open the Deleted tab and wait for the list");

        // The selection only serves the bulk Restore and Delete permanently, so a Reader has none. Without deletions
        // (the mock) the page has no rows, so the row checks need a target with deletions.
        await deleted.OpenAsync();
        await deleted.WaitForListAsync();
        await Expect(deleted.SelectCheckboxes).ToHaveCountAsync(0);
        await Expect(deleted.BulkActions).ToHaveCountAsync(0);
        if (await deleted.NothingDeleted.IsVisibleAsync())
        {
            TestContext.Current?.Output.WriteLine("The target has no deleted annotation: the rows of a Reader were not checked.");
        }
        else
        {
            await deleted.ActionsButtons.First.ClickAsync();
            await Expect(deleted.MenuItems).ToHaveTextAsync(["Show details"]);
        }

        await Step(5, "Open the Compare views tab");
        await compare.OpenAsync();
        await modeling.ExpectSelectedAsync("Compare views");
        await Expect(compare.KeyPicker).ToBeVisibleAsync();
    }

    // MOD-TAB-04: A Contributor gets four tabs, the Administrators only lock and no Delete permanently.
    // A Contributor's header has no Export & Import, and its URL shows the lock "Administrators only" under the four
    // other tabs with none selected. On Deleted, the subject the test deleted offers the restores but not Delete
    // permanently, in its row menu and in the bulk toolbar of a selection; the bulk Restore brings it back. The subject
    // comes from the JSON model (ModelingTabsTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedSubjects))]
    [TestCase(43)]
    [UserRole(Role.Contributor)]
    public async Task Modeling_Contributor_GetsNoAdministratorFeatures(AnnotationKeyModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var subject = model.Key;
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(subject);
        var detail = new AnnotationDetail(App, Routes);
        await detail.OpenAsync(subject);
        await detail.DeleteAsync(subject);

        var modeling = new ModelingPage(App, Routes);
        var schemas = new ModelingSchemaPage(App, Routes);
        await Step(1, "Open the Schemas tab");
        await modeling.OpenAsync("schemas");
        await Expect(modeling.HeaderTabs).ToHaveTextAsync(["Schemas", "Templates", "Deleted", "Compare views"]);
        await modeling.ExpectSelectedAsync("Schemas");
        await Expect(schemas.NewSchemaButton).ToBeVisibleAsync();

        await Step(2, "Open the Export & Import tab");
        var exportImport = new ModelingExportImportPage(App, Routes);
        await exportImport.OpenAsync();
        await Expect(exportImport.AdministratorsOnly).ToBeVisibleAsync();
        await Expect(exportImport.AdministratorsOnlyDescription).ToBeVisibleAsync();
        await Expect(modeling.HeaderTabs).ToHaveTextAsync(["Schemas", "Templates", "Deleted", "Compare views"]);
        await Expect(modeling.SelectedTabs).ToHaveCountAsync(0);
        await Expect(exportImport.ExportRegion).ToHaveCountAsync(0);
        await Expect(exportImport.ImportRegion).ToHaveCountAsync(0);

        await Step(3, "Click the tab \"Deleted\"");
        var deleted = new ModelingDeletedPage(App, Routes);
        await modeling.SelectTabAsync("Deleted");
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await Expect(deleted.Row(subject)).ToBeVisibleAsync();

        await Step(4, "Open the subject's actions");
        await deleted.OpenActionsAsync(subject);
        await Expect(deleted.MenuItems).ToHaveTextAsync(["Show details", "Restore", "Restore without descendants"]);
        await Expect(deleted.MenuItem("Delete permanently")).ToHaveCountAsync(0);

        await Step(5, "Close the menu and select the subject");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(deleted.MenuItems).ToHaveCountAsync(0);
        await deleted.SelectCheckbox(subject).CheckAsync();
        await Expect(deleted.BulkActions).ToContainTextAsync("1 selected");
        await Expect(deleted.BulkRestoreButton).ToBeVisibleAsync();
        await Expect(deleted.BulkDeletePermanentlyButton).ToHaveCountAsync(0);

        await Step(6, "Click \"Restore\" in \"Bulk actions\"");
        await deleted.BulkRestoreButton.ClickAsync();
        await Expect(App.Toast($"{subject} restored")).ToBeVisibleAsync();
        await Expect(deleted.Row(subject)).ToHaveCountAsync(0);
    }

    // MOD-TAB-05: Modeling returns to the last tab, detail and query after another section.
    // The sidebar's Modeling brings back the last tab with its query (Deleted with Show cascaded) after another section
    // and, on a desktop, the last open detail (the Responsibility template, only read); Modeling again while on Modeling
    // opens Schemas. The memory lives in the page, so after the first page load every step navigates by clicks. Below
    // 1024 px the detail covers the tabs or the navigation, so the detail's steps are left out there.
    [Test]
    [TestCase(44)]
    [NoInputModel("It only turns on Show cascaded, opens a template, moves between Modeling and other sections, and looks at what comes back.")]
    [UserRole(Role.Editor)]
    public async Task Modeling_ReturnFromOtherSection_RestoresLastTab()
    {
        var modeling = new ModelingPage(App, Routes);
        var deleted = new ModelingDeletedPage(App, Routes);
        var templates = new ModelingTemplatePage(App, Routes);

        await Step(1, "Open the Deleted tab and turn on \"Show cascaded\"");
        await deleted.OpenAsync();
        await deleted.ShowCascaded.ClickAsync();
        await App.ExpectQueryAsync("cascaded", "1");
        await Expect(deleted.ShowCascaded).ToBeCheckedAsync();

        await Step(2, "Go to \"Annotations\"");
        await App.NavigateAsync("Annotations");
        await App.ExpectAtAsync(Routes.Annotations);
        await Expect(new AnnotationsPage(App, Routes).Filter).ToBeVisibleAsync();

        await Step(3, "Go to \"Modeling\"");
        await App.NavigateAsync("Modeling");
        await App.ExpectAtAsync(Routes.ModelingTab("deleted"));
        await App.ExpectQueryAsync("cascaded", "1");
        await modeling.ExpectSelectedAsync("Deleted");
        await Expect(deleted.ShowCascaded).ToBeCheckedAsync();

        if (App.HasDockedSidebar)
        {
            await Step(4, "Click the tab \"Templates\" and open the Responsibility row");
            await modeling.SelectTabAsync("Templates");
            await templates.ListRow("rst").ClickAsync();
            await App.ExpectAtAsync(Routes.Template("rst"));
            await Expect(templates.Panel.Root).ToBeVisibleAsync();

            await Step(5, "Go to \"Configurations\", then to \"Modeling\"");
            await App.NavigateAsync("Configurations");
            await App.ExpectAtAsync(Routes.Configurations);
            await App.NavigateAsync("Modeling");
            await App.ExpectAtAsync(Routes.Template("rst"));
            await Expect(templates.Panel.Root).ToBeVisibleAsync();
            await modeling.ExpectSelectedAsync("Templates");
        }

        await Step(6, "Go to \"Modeling\" again");
        await App.NavigateAsync("Modeling");
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));
        await modeling.ExpectSelectedAsync("Schemas");
    }

    // MOD-TAB-06: A dirty schema editor asks Discard changes? before another tab opens.
    // After its first save (v1) the schema of a new responsibility is clean; a change marks the page title with "● " and
    // a click on another tab asks "Discard changes?". Keep editing stays with the draft, Discard opens the tab and drops
    // it, so the schema still holds v1. Desktop only: below 1024 px the detail covers the tabs. The schema and its
    // change come from the JSON model (ModelingTabsTests.json).
    [Test]
    [MethodDataSource(nameof(Drafts))]
    [TestCase(46)]
    [UserRole(Role.Editor)]
    [DesktopOnly]
    public async Task Modeling_LeaveDirtySchemaEditor_AsksToDiscard(SchemaDraftModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Annotation;
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var modeling = new ModelingPage(App, Routes);
        var schema = new ModelingSchemaPage(App, Routes);
        await Step(1, "Open the schema, replace the document and press Ctrl+S");
        await schema.OpenAnnotationAsync(key);
        await schema.CreateAsync(model.Schema.ToJsonString());
        await Expect(schema.SaveButton).ToBeDisabledAsync();
        await Expect(Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        await Step(2, "Change \"string\" to \"number\" in the editor");
        await schema.ReplaceInDocumentAsync(model.Change.From, model.Change.To);
        await Expect(Page).ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());
        await Expect(schema.SaveButton).ToBeEnabledAsync();

        var discard = new DiscardChangesDialog(App);
        await Step(3, "Click the tab \"Templates\"");
        await modeling.Tab("Templates").ClickAsync();
        await discard.ExpectOpenAsync();
        await Expect(discard.Description).ToHaveTextAsync(DiscardChangesDialog.DescriptionText);

        await Step(4, "Click \"Keep editing\"");
        await discard.KeepEditingAsync();
        await App.ExpectAtAsync(Routes.AnnotationSchema(key));
        await modeling.ExpectSelectedAsync("Schemas");
        await Expect(schema.Document.Content).ToContainTextAsync(model.Change.To);

        await Step(5, "Click the tab \"Templates\", then \"Discard\"");
        await modeling.Tab("Templates").ClickAsync();
        await discard.DiscardAsync();
        await App.ExpectAtAsync(Routes.ModelingTab("templates"));
        await modeling.ExpectSelectedAsync("Templates");
        await Expect(Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        await Step(6, "Open the schema again");
        await schema.OpenAnnotationAsync(key);
        await Expect(schema.Document.Content).ToContainTextAsync(model.Change.From);
        await Expect(schema.Document.Content).Not.ToContainTextAsync(model.Change.To);
    }
}
