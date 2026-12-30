using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static _42.Platform.UI.Admin.Automation.Support.KeyValueExportFiles;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Roles: what a Reader and a Contributor get in the values store, each in the project of Target:RoleProjects for its
// role (on the mock northwind/portal and acme/shipping, where the signed-in user holds exactly that role; the UI
// follows the project's role). A Reader reads and exports without the secret values; a Contributor writes public keys
// only, without secret levels and without the secret values of Export.
[Area(Area.KeyValues)]
public sealed class KeyValueRoleTests : PlatformTest
{
    // The model of KeyValues_Contributor_CreatesPublicKeysOnly (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueContributorModel>> ContributorChanges()
        => JsonModels.Read<KeyValueContributorModel>(typeof(KeyValueRoleTests), nameof(KeyValues_Contributor_CreatesPublicKeysOnly));

    // KV-ROL-01: A Reader sees Values store read-only and can export it.
    // A Reader has the search and Export but neither Import nor New key; Export offers the three formats without
    // "Include secret values", and the key/value document carries no secret's value. The Reader's view is not known on
    // a live target, and the mock's has no pair, so the document's items are only counted, not named.
    [Test]
    [TestCase(212)]
    [NoInputModel("It only opens the values store as a Reader, looks at its controls and downloads the export.")]
    [UserRole(Role.Reader)]
    public async Task KeyValues_Reader_SeesReadOnlyStore()
    {
        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store of the Reader project");
        await keyValues.OpenAsync();
        await Expect(keyValues.Search).ToBeVisibleAsync();
        await Expect(keyValues.ExportButton).ToBeVisibleAsync();
        await Expect(keyValues.ImportButton).ToHaveCountAsync(0);
        await Expect(keyValues.NewKeyButton).ToHaveCountAsync(0);

        await Step(2, "Click \"Export\"");
        var export = new KeyValueExportMenu(App);
        await export.OpenAsync();
        await Expect(export.FormatItems).ToHaveTextAsync(KeyValueExportMenu.Formats);
        await Expect(export.IncludeSecretValues).ToHaveCountAsync(0);

        await Step(3, "Click \"Key/value document (JSON)\"");
        var file = await DownloadAsync(() => export.Format(KeyValueExportMenu.Document).ClickAsync(), 30_000);
        await ExpectFileNameAsync(file, $"{Routes.Organization}-{Routes.Project}-{Routes.View}.key-values.json");
        IReadOnlyList<JsonObject> items = [];
        await Verify($"the document has the format \"{DocumentFormat}\"", () => { items = DocumentItems(file); });
        await Verify($"none of the document's {items.Count} item(s) is a secret with a value", () => ExpectNoSecretValues(items));
    }

    // KV-ROL-02: A Contributor creates and edits only public keys.
    // A Contributor's New key offers only Public, also with Secret on; the new key's value is editable and saved as a
    // new version, but there is no Set new value. Export has no "Include secret values", and Import offers no Mark and
    // only Public per row; Cancel imports nothing. The key, its two values and the line of the import come from the
    // JSON model (KeyValueRoleTests.json).
    [Test]
    [MethodDataSource(nameof(ContributorChanges))]
    [TestCase(213)]
    [UserRole(Role.Contributor)]
    public async Task KeyValues_Contributor_CreatesPublicKeysOnly(KeyValueContributorModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v", PlatformData.Slug("value"));
        Placeholders.Set("v2", PlatformData.Slug("value"));
        var prefix = Placeholders.Set("prefix", PlatformData.KeyValuePrefix());
        Placeholders.Set("env", PlatformData.ToEnvKey(prefix));
        var model = Fill(declared);

        // The key that the import would make of the line.
        var password = KeyValueEntry.FromEnvLine(model.PasswordLine).Key;

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store of the Contributor project");
        await keyValues.OpenAsync();
        await Expect(keyValues.ExportButton).ToBeVisibleAsync();
        await Expect(keyValues.ImportButton).ToBeVisibleAsync();
        await Expect(keyValues.NewKeyButton).ToBeVisibleAsync();

        await Step(2, "Click \"New key\", open \"Protection level\"");
        await keyValues.OpenNewKeyAsync();
        await keyValues.NewKeyLevel.ClickAsync();
        await ExpectOnlyPublicAsync(keyValues);

        await Step(3, "Switch \"Secret\" on");
        await keyValues.NewKeySecret.SetCheckedAsync(true);
        await Expect(keyValues.NewKeyLevel).ToHaveTextAsync("Public");

        await Step(4, "Fill \"Key\" and \"Value\", click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.Value);
        await keyValues.CreateButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.KeyValue(model.Key));

        var detail = new KeyValueDetail(App, Routes, model.Key);
        await Expect(detail.Value).ToBeEditableAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();
        await Expect(detail.SetNewValueButton).ToHaveCountAsync(0);

        await Step(5, "Change \"Value\", click \"Save\"");
        await detail.Value.FillAsync(model.NewValue);
        await detail.SaveAsync(2);

        await Step(6, "Close the detail, then click \"Export\"");

        // On a phone the detail covers the navbar's actions.
        await detail.CloseAsync();
        var export = new KeyValueExportMenu(App);
        await export.OpenAsync();
        await Expect(export.FormatItems).ToHaveTextAsync(KeyValueExportMenu.Formats);
        await Expect(export.IncludeSecretValues).ToHaveCountAsync(0);

        await Step(7, "Close the menu with Escape, click \"Import\", paste a password line, click \"Next\"");
        await export.CloseAsync();

        var import = new KeyValueImportDialog(App);
        await import.OpenAsync();
        await import.PasteAndReviewAsync(model.PasswordLine);
        await Expect(import.MarkPattern).ToHaveCountAsync(0);
        await import.Level(password).ClickAsync();
        await ExpectOnlyPublicAsync(keyValues);

        await Step(8, "Click \"Back\", then \"Cancel\", open the imported key by URL");
        await import.BackAsync();
        await import.CancelAsync();
        var imported = new KeyValueDetail(App, Routes, password);
        await imported.OpenAsync();
        await Expect(imported.NotFoundAlert).ToBeVisibleAsync();
    }

    // The open level select offers Public only; picking it closes the list without a change (Escape could close the
    // dialog around it).
    private static async Task ExpectOnlyPublicAsync(KeyValuesPage keyValues)
    {
        await Expect(keyValues.SelectOption("Public")).ToBeVisibleAsync();
        await Expect(keyValues.SelectOptions).ToHaveCountAsync(1);
        await keyValues.SelectOption("Public").ClickAsync();
        await Expect(keyValues.SelectOptions).ToHaveCountAsync(0);
    }
}
