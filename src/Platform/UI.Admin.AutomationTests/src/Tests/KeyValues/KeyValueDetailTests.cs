using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Detail: the Value tab of a public key, edited in place with Save and Ctrl+S, its metadata and the binding source
// with its copy button, the unsaved-changes guard before the Versions tab, and a concurrent change answered with
// Reload or Overwrite.
[Area(Area.KeyValues)]
public sealed partial class KeyValueDetailTests : PlatformTest
{
    // The model of KeyValues_EditPublicValue_SavesNewVersions (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueEditsModel>> Edits()
        => JsonModels.Read<KeyValueEditsModel>(typeof(KeyValueDetailTests), nameof(KeyValues_EditPublicValue_SavesNewVersions));

    // The model of KeyValues_BindingSource_ChangesCopiedBinding (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePairModel>> Bindings()
        => JsonModels.Read<KeyValuePairModel>(typeof(KeyValueDetailTests), nameof(KeyValues_BindingSource_ChangesCopiedBinding));

    // The model of KeyValues_UnsavedChanges_AskBeforeVersions (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueChangeModel>> Drafts()
        => JsonModels.Read<KeyValueChangeModel>(typeof(KeyValueDetailTests), nameof(KeyValues_UnsavedChanges_AskBeforeVersions));

    // The model of KeyValues_ConcurrentChange_OffersReloadOrOverwrite (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueConflictModel>> Conflicts()
        => JsonModels.Read<KeyValueConflictModel>(typeof(KeyValueDetailTests), nameof(KeyValues_ConcurrentChange_OffersReloadOrOverwrite));

    // KV-DET-01: Edit a public value in place and save it.
    // Save is enabled only while the value differs; Save and Ctrl/Cmd+S in the textbox each save a new version, which a
    // page load still shows, and the Versions tab lists all three with only the older ones expiring. The key and the
    // three values come from the JSON model (KeyValueDetailTests.json).
    [Test]
    [MethodDataSource(nameof(Edits))]
    [TestCase(48)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_EditPublicValue_SavesNewVersions(KeyValueEditsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v1", PlatformData.Slug("value"));
        Placeholders.Set("v2", PlatformData.Slug("value"));
        Placeholders.Set("v3", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.First);

        var detail = new KeyValueDetail(App, Routes, model.Key);

        await Step(1, "Look at the save row of the \"Value\" tab");
        await Expect(detail.SaveButton).ToBeDisabledAsync();
        await Expect(detail.UnsavedChanges).ToBeHiddenAsync();

        await Step(2, "Change \"Value\"");
        await detail.Value.FillAsync(model.Second);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();
        await Expect(detail.SaveButton).ToBeEnabledAsync();

        await Step(3, "Click \"Save\"");
        await detail.SaveAsync(2);
        await Expect(detail.UnsavedChanges).ToBeHiddenAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();
        await Expect(detail.Version).ToHaveTextAsync("v2");

        await Step(4, "Change the value and press Ctrl+S");
        await detail.Value.FillAsync(model.Third);
        await detail.SaveWithKeyboardAsync(detail.Value, 3);
        await Expect(detail.Version).ToHaveTextAsync("v3");

        await Step(5, "Reload the page");
        await detail.OpenAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Third);
        await Expect(detail.Version).ToHaveTextAsync("v3");

        await Step(6, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        await Expect(detail.Versions.VersionCells).ToHaveTextAsync(["v3(current)", "v2", "v1"]);
        await Expect(detail.Versions.Cell(3, "Expires")).ToHaveTextAsync("—");
        await Expect(detail.Versions.Cell(2, "Expires")).ToHaveTextAsync(Digit());
        await Expect(detail.Versions.Cell(1, "Expires")).ToHaveTextAsync(Digit());
    }

    // KV-DET-02: The metadata and the binding source of a key.
    // A new public key shows its level, version, author (the signed-in user), creation and content type; the binding
    // follows the binding source, its copy button copies the shown binding (no secret toast for a binding), and the
    // header's copy button copies the key. The key and its value come from the JSON model (KeyValueDetailTests.json).
    [Test]
    [MethodDataSource(nameof(Bindings))]
    [TestCase(49)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_BindingSource_ChangesCopiedBinding(KeyValuePairModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v", PlatformData.Slug("value"));
        var model = Fill(declared);
        await InstallClipboardRecorderAsync();

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);

        var detail = new KeyValueDetail(App, Routes, model.Key);
        var author = await App.SignedInNameAsync();

        await Step(1, "Look at the metadata");
        await Expect(detail.LevelBadge).ToHaveTextAsync("Public");
        await Expect(detail.Version).ToHaveTextAsync("v1");
        await Expect(detail.Author).ToHaveTextAsync(author);

        // The date in any of the app's formats, then the time: the project's setting picks the format.
        await Expect(detail.Created).ToHaveTextAsync(new Regex($@"^\s*{Regex.Escape(author)},\s+(?=\d)[^,]*\d{{4}}[^,]*\s\d{{2}}:\d{{2}}\b"));
        await Expect(detail.ContentType).ToHaveTextAsync("text/plain");

        await Step(2, "Look at the binding");
        await Expect(detail.BindingSource).ToHaveTextAsync("default source");
        await Expect(detail.Binding).ToHaveTextAsync($"@{detail.Key}");

        await Step(3, "Pick \"public only\" in \"Binding source\"");
        await detail.PickBindingSourceAsync("public only");
        await Expect(detail.Binding).ToHaveTextAsync($"@public({detail.Key})");

        await Step(4, "Click the binding's \"Copy to clipboard\"");
        await detail.BindingCopyButton.ClickAsync();
        await WaitForCopiedTextAsync($"@public({detail.Key})");
        await App.ExpectNoToastAsync();

        await Step(5, "Pick \"secret only\", then \"default source\"");
        await detail.PickBindingSourceAsync("secret only");
        await Expect(detail.Binding).ToHaveTextAsync($"@secret({detail.Key})");
        await detail.PickBindingSourceAsync("default source");
        await Expect(detail.Binding).ToHaveTextAsync($"@{detail.Key}");

        await Step(6, "Click \"Copy to clipboard\" next to the key's heading");
        await detail.KeyCopyButton.ClickAsync();
        await WaitForCopiedTextAsync(detail.Key);
    }

    // KV-DET-03: Unsaved changes ask before switching to Versions.
    // A changed value marks the page title with "● "; the Versions tab asks "Discard changes?": Keep editing stays on
    // the Value tab with the draft, Discard opens Versions, and the Value tab shows the saved value again. The key, its
    // value and the draft come from the JSON model (KeyValueDetailTests.json).
    [Test]
    [MethodDataSource(nameof(Drafts))]
    [TestCase(51)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_UnsavedChanges_AskBeforeVersions(KeyValueChangeModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("a", PlatformData.Slug("value"));
        Placeholders.Set("b", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);

        var detail = new KeyValueDetail(App, Routes, model.Key);

        await Step(1, "Change \"Value\" without saving");
        await detail.Value.FillAsync(model.NewValue);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();
        await Expect(App.Page).ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        var discard = new DiscardChangesDialog(App);

        await Step(2, "Click \"Versions\"");
        await detail.VersionsTab.ClickAsync();
        await discard.ExpectOpenAsync();
        await Expect(discard.Description).ToHaveTextAsync(DiscardChangesDialog.DescriptionText);
        await Expect(discard.KeepEditingButton).ToBeVisibleAsync();
        await Expect(discard.DiscardButton).ToBeVisibleAsync();

        await Step(3, "Click \"Keep editing\"");
        await discard.KeepEditingAsync();
        await App.ExpectAtAsync(Routes.KeyValue(model.Key));
        await Expect(detail.Value).ToHaveValueAsync(model.NewValue);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();

        await Step(4, "Click \"Versions\", then \"Discard\"");
        await detail.VersionsTab.ClickAsync();
        await discard.DiscardAsync();
        await App.ExpectAtAsync(Routes.KeyValueVersions(model.Key));
        await Expect(App.Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        await Step(5, "Click \"Value\"");
        await detail.OpenValueAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Value);
        await Expect(detail.UnsavedChanges).ToBeHiddenAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();
    }

    // KV-DET-04: A concurrent change offers Reload or Overwrite.
    // Another writer saves the key while this page holds a draft: the save sends the loaded version and gets the alert
    // "Someone else changed this key" with the newer version and its author. Reload takes the other value; after a
    // second concurrent change, Overwrite saves the draft as the newest version over both. The key, its value, the
    // draft and the other writer's values come from the JSON model (KeyValueDetailTests.json).
    [Test]
    [MethodDataSource(nameof(Conflicts))]
    [TestCase(53)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_ConcurrentChange_OffersReloadOrOverwrite(KeyValueConflictModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("a", PlatformData.Slug("value"));
        Placeholders.Set("b", PlatformData.Slug("value"));
        Placeholders.Set("c", PlatformData.Slug("value"));
        Placeholders.Set("d", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Original);

        var detail = new KeyValueDetail(App, Routes, model.Key);
        var author = await App.SignedInNameAsync();

        await Step(1, "Change \"Value\" without saving");
        await detail.Value.FillAsync(model.Draft);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();

        await Step(2, "Let another writer save a new value");
        await WriteConcurrentlyAsync(detail.Key, model.Theirs, 2);
        await Expect(detail.Value).ToHaveValueAsync(model.Draft);
        await Expect(detail.Version).ToHaveTextAsync("v1");

        await Step(3, "Click \"Save\"");
        await detail.SaveButton.ClickAsync();
        await Expect(detail.ConflictAlert).ToBeVisibleAsync();
        await App.ExpectNoToastAsync();
        await Expect(detail.ConflictDescription).ToHaveTextAsync($"It is at version 2 now ({author}). Reload to see it, or overwrite with your value.");
        await Expect(detail.ReloadButton).ToBeVisibleAsync();
        await Expect(detail.OverwriteButton).ToBeVisibleAsync();

        await Step(4, "Click \"Reload\"");
        await detail.ReloadButton.ClickAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Theirs);
        await Expect(detail.ConflictAlert).ToBeHiddenAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();

        await Step(5, "Change \"Value\" while another writer saves a new value");
        await detail.Value.FillAsync(model.Draft);
        await WriteConcurrentlyAsync(detail.Key, model.TheirsAgain, 3);
        await Expect(detail.Value).ToHaveValueAsync(model.Draft);

        await Step(6, "Click \"Save\"");
        await detail.SaveButton.ClickAsync();
        await Expect(detail.ConflictDescription).ToContainTextAsync("It is at version 3 now");

        await Step(7, "Click \"Overwrite\"");
        await detail.OverwriteButton.ClickAsync();
        await Expect(App.Toast("Saved as version 4")).ToBeVisibleAsync();
        await Expect(detail.ConflictAlert).ToBeHiddenAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Draft);
        await Expect(detail.Version).ToHaveTextAsync("v4");

        await Step(8, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        await Expect(detail.Versions.VersionCells).ToHaveTextAsync(["v4(current)", "v3", "v2", "v1"]);
    }

    // The other writer of the key: on the mock a PUT of the value without an expected version from inside the page
    // (MSW keeps it in this tab's data); on a deployed target a second page of the context that saves it through its
    // own detail. Neither reloads nor focuses this page, whose detail keeps the version it loaded.
    private async Task WriteConcurrentlyAsync(string key, string value, int expectedVersion)
    {
        if (Target.IsMock)
        {
            var response = await MockApi.FetchAsync(
                "PUT",
                MockApi.ViewPath($"key-values/{key}"),
                new Dictionary<string, string> { ["Value"] = value });
            await Verify(
                $"another writer saved \"{value}\" as version {expectedVersion}",
                async () =>
                {
                    await Assert.That(response.Status).IsEqualTo(200);
                    await Assert.That(response.Json()?["Version"]?.GetValue<int>()).IsEqualTo(expectedVersion);
                });
            return;
        }

        var other = await OpenSecondPageAsync();
        var otherDetail = new KeyValueDetail(other, Routes, key);
        await otherDetail.OpenAsync();
        await otherDetail.Value.FillAsync(value);
        await otherDetail.SaveAsync(expectedVersion);
        await other.Page.CloseAsync();
    }

    [GeneratedRegex(@"\d")]
    private static partial Regex Digit();
}
