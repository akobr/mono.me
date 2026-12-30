using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// Templates: the Templates list and the template editor (create, JSON Patch saves with their change count, versions,
// the typed delete by the type's code) and the conflict dialog after a concurrent change. A template changes the
// effective document of every configuration of its type in the view, so the tests work in a disposable project only.
[Area(Area.Modeling)]
public sealed class ModelingTemplateTests : PlatformTest
{
    // Pretty-printed as the admin UI copies a document: two spaces and \n line breaks on every system.
    private static readonly JsonSerializerOptions PrettyPrinted = new() { WriteIndented = true, NewLine = "\n" };

    // The template the conflict test saves from a second page on a deployed target (another writer), opened once.
    private ModelingTemplatePage? otherWriter;

    // The model of Templates_CreateEditAndDelete_KeepsVersions (JsonModels).
    public static IEnumerable<TestDataRow<TemplateHistoryModel>> Histories()
        => JsonModels.Read<TemplateHistoryModel>(typeof(ModelingTemplateTests), nameof(Templates_CreateEditAndDelete_KeepsVersions));

    // The model of Templates_ConcurrentChange_OpensConflictDialog (JsonModels).
    public static IEnumerable<TestDataRow<TemplateConflictModel>> Conflicts()
        => JsonModels.Read<TemplateConflictModel>(typeof(ModelingTemplateTests), nameof(Templates_ConcurrentChange_OpensConflictDialog));

    // MOD-TPL-01: Create, edit, version and delete a template.
    // A new project lists the seven types; Responsibility has no template and no configuration. Create template saves
    // a document as v1, a changed value counts as one change and saves as v2, and the Versions compare v2 with v1 in one
    // changed line. The typed delete asks for the type's code; the detail then shows "No responsibility template",
    // closing it asks nothing (424-158), and the list shows "No template" again. The type and the two versions come
    // from the JSON model (ModelingTemplateTests.json).
    [Test]
    [MethodDataSource(nameof(Histories))]
    [TestCase(147)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Templates_CreateEditAndDelete_KeepsVersions(TemplateHistoryModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();
        var template = new ModelingTemplatePage(App, project);
        await Step(1, "Open the Templates tab");
        await template.OpenListAsync();
        await Expect(template.TemplateListRows).ToHaveCountAsync(7);
        var row = template.ListRow(model.Type);
        await Expect(row).ToContainTextAsync("No template");
        await Expect(row).ToContainTextAsync("0 configurations");

        await Step(2, "Open the Responsibility row");
        await row.ClickAsync();
        await App.ExpectAtAsync(project.Template(model.Type));
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Responsibility template", Exact = true })).ToBeVisibleAsync();
        await Expect(template.NoTemplate).ToHaveTextAsync("No responsibility template");
        await Expect(template.NoTemplateDescription).ToBeVisibleAsync();
        await Expect(template.CreateTemplateButton).ToBeVisibleAsync();

        await Step(3, "Click \"Create template\", enter the template and press Ctrl+S");
        await template.CreateAsync(model.V1.ToJsonString());
        await Expect(template.VersionBadge(1)).ToBeVisibleAsync();
        await Expect(template.DeleteButton).ToBeVisibleAsync();

        await Step(4, "Change the retries from 2 to 3");
        await template.SetDocumentAsync(model.V2.ToJsonString());
        await Expect(template.Changes).ToHaveTextAsync("1 change(s)");
        await Expect(template.SaveButton).ToBeEnabledAsync();

        await Step(5, "Press Ctrl+S");
        await template.SaveAsync(2);
        await Expect(template.VersionBadge(2)).ToBeVisibleAsync();

        await Step(6, "Click the tab \"Versions\", then \"Compare with previous\" on v2");
        var versions = template.Versions;
        await template.VersionsTab.ClickAsync();
        await App.ExpectQueryAsync("tab", "versions");
        await versions.WaitForTimelineAsync();
        await Expect(versions.Rows).ToHaveCountAsync(2);
        await Expect(versions.Rows.Nth(0)).ToContainTextAsync("v2");
        await Expect(versions.CurrentBadge(2)).ToBeVisibleAsync();
        await Expect(versions.Rows.Nth(1)).ToContainTextAsync("v1");
        await versions.CompareWithPreviousAsync(2);
        await App.ExpectQueryAsync("from", "1");
        await Expect(versions.CompareHeader(1, 2)).ToBeVisibleAsync();
        await Expect(versions.DiffSummary).ToHaveTextAsync("+1 −1 · 1 change");

        await Step(7, "Click the tab \"Edit\" and \"Delete\", type rst and click \"Delete\"");

        // Delete is in the save bar, under the toast of the second save on a phone.
        await template.EditTab.ClickAsync();
        await App.ExpectQueryAsync("tab", null);
        await App.ExpectToastsGoneAsync();
        await template.DeleteButton.ClickAsync();
        var delete = template.DeleteDialog("responsibility");
        await delete.ExpectOpenAsync();
        await Expect(delete.Description).ToHaveTextAsync("Configurations of this type stop inheriting its values.");
        await Expect(delete.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {model.Type} to confirm");
        await Expect(delete.Button("Delete")).ToBeDisabledAsync();

        await delete.TypeConfirmationAsync(model.Type);
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast("Template deleted")).ToBeVisibleAsync();

        // Until the template's 404 arrives the editor still shows Save; then the empty state replaces it.
        await Expect(template.NoTemplate).ToHaveTextAsync("No responsibility template");
        await Expect(template.CreateTemplateButton).ToBeVisibleAsync();
        await Expect(template.DeleteButton).ToHaveCountAsync(0);
        await Expect(template.CreateButton).ToHaveCountAsync(0);
        await Expect(Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());
        await Step(8, "Close the detail");
        await template.Panel.CloseAsync();
        await Expect(new DiscardChangesDialog(App).Root).ToHaveCountAsync(0);

        await App.ExpectAtAsync(project.ModelingTab("templates"));
        await Expect(template.ListRow(model.Type)).ToContainTextAsync("No template");
    }

    // MOD-TPL-02: A concurrent template change opens the conflict dialog.
    // While this editor has an unsaved change of the Responsibility template (v1), another writer saves the template
    // (v2): the save's JSON Patch tests the old value, so the conflict dialog compares the stored template with the draft.
    // "Reload, discard mine" takes the stored one. After a second concurrent save (v3), "Copy mine" copies the draft and
    // "Overwrite" saves it as v4. The other writer is an in-page PUT on the mock (a second tab has a mock database of
    // its own) and a second page of the same sign-in on a deployed target. The type and the templates of both writers
    // come from the JSON model (ModelingTemplateTests.json).
    [Test]
    [MethodDataSource(nameof(Conflicts))]
    [TestCase(149)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Templates_ConcurrentChange_OpensConflictDialog(TemplateConflictModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        await InstallClipboardRecorderAsync();
        var project = await CreateDisposableProjectAsync();
        var template = new ModelingTemplatePage(App, project);
        await template.OpenAsync(model.Type);
        await template.CreateAsync(model.Saved.ToJsonString());

        await Step(1, "Change the retries from 2 to 5 without saving");
        await template.SetDocumentAsync(model.Draft.ToJsonString());
        await Expect(template.Changes).ToHaveTextAsync("1 change(s)");

        await Step(2, "Let another writer save the template with retries 9");
        await SaveTemplateElsewhereAsync(project, model.Type, model.Elsewhere[0], expectedVersion: 2);
        await Expect(template.Changes).ToHaveTextAsync("1 change(s)");

        await Step(3, "Press Ctrl+S and show the split diff");
        var conflict = new ConfigurationConflictDialog(App);
        await Expect(template.SaveButton).ToBeEnabledAsync();
        await template.Document.PressSaveAsync();
        await conflict.ExpectOpenAsync();
        await conflict.ShowSplitDiffAsync();
        await Expect(conflict.TheirsLabel).ToBeVisibleAsync();
        await Expect(conflict.YoursLabel).ToBeVisibleAsync();
        await Expect(conflict.CopyMineButton).ToBeVisibleAsync();
        await Expect(conflict.ReloadButton).ToBeVisibleAsync();
        await Expect(conflict.OverwriteButton).ToBeVisibleAsync();

        await Step(4, "Click \"Reload, discard mine\"");
        await conflict.ReloadAsync();
        await Expect(template.Document.Content).ToContainTextAsync(RetriesOf(model.Elsewhere[0]));
        await Expect(template.SaveButton).ToBeDisabledAsync();

        await Step(5, "Change 9 to 5, let another writer save 7 and press Ctrl+S");
        await template.SetDocumentAsync(model.Draft.ToJsonString());
        await SaveTemplateElsewhereAsync(project, model.Type, model.Elsewhere[1], expectedVersion: 3);
        await Expect(template.SaveButton).ToBeEnabledAsync();
        await template.Document.PressSaveAsync();
        await conflict.ExpectOpenAsync();

        await Step(6, "Click \"Copy mine\"");
        await conflict.CopyMineButton.ClickAsync();
        await Expect(conflict.CopiedButton).ToBeVisibleAsync();
        await WaitForCopiedTextAsync(model.Draft.ToJsonString(PrettyPrinted));

        await Step(7, "Click \"Overwrite\"");
        await conflict.OverwriteAsync();
        await Expect(App.Toast("Template saved (v4)")).ToBeVisibleAsync();
        await Expect(template.Document.Content).ToContainTextAsync(RetriesOf(model.Draft));
    }

    // The retries of the template, as the editor shows them, compact or indented.
    private static Regex RetriesOf(JsonObject template)
    {
        return new Regex($"\"retries\":\\s*{template["retries"]!.GetValue<int>()}\\b");
    }

    // Another writer saves the document as the type's template of the project, the expected version: on the mock a PUT of
    // the whole template through the page's fetch (the mock serves it without the editor's JSON Patch tests), on a
    // deployed target the editor of a second page, which saves its own change as a patch.
    private async Task SaveTemplateElsewhereAsync(AppRoutes project, string type, JsonObject document, int expectedVersion)
    {
        if (Target.IsMock)
        {
            var mock = new MockApi(App, project);
            var answer = await mock.FetchAsync(
                "PUT",
                mock.ViewPath($"template/{type}"),
                document);
            await Verify(
                $"the save of the other writer answered 200 with Version {expectedVersion} for {document.ToJsonString()}",
                async () =>
                {
                    await Assert.That(answer.Status).IsEqualTo(200);
                    await Assert.That(answer.Json()?["Version"]?.GetValue<int>()).IsEqualTo(expectedVersion);
                });
            return;
        }

        if (otherWriter is null)
        {
            otherWriter = new ModelingTemplatePage(await OpenSecondPageAsync(), project);
            await otherWriter.OpenAsync(type);
        }

        await otherWriter.SetDocumentAsync(document.ToJsonString());
        await otherWriter.SaveAsync(expectedVersion);
    }
}
