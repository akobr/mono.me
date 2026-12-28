using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Lifecycle: Delete, the Deleted keys and restore, in a disposable project (the list must hold only the test's keys,
// and "Select all" selects every listed key). A delete from the row menu restored from the detail, the removal for
// good through Delete permanently and Purge, bulk delete and bulk restore of selected keys, and a New key over a
// deleted key that continues its version numbers. Desktop only: the phone's list has no row menu and no selection.
[Area(Area.KeyValues)]
public sealed partial class KeyValueLifecycleTests : PlatformTest
{
    private const string EmptyActive = "No key values in this view";
    private const string EmptyDeleted = "No deleted keys";
    private const string EmptyDeletedDescription = "Deleted keys can be restored here for 90 days.";

    // The description of the toast "'<key>' deleted".
    private const string DeletedToastDescription = "Restore it from the Deleted keys.";

    // The model of KeyValues_DeleteFromRowMenu_RestoresFromDetail (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePairModel>> Deletions()
        => JsonModels.Read<KeyValuePairModel>(typeof(KeyValueLifecycleTests), nameof(KeyValues_DeleteFromRowMenu_RestoresFromDetail));

    // The model of KeyValues_DeletePermanentlyAndPurge_RemoveForGood (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueTwoPairsModel>> Purges()
        => JsonModels.Read<KeyValueTwoPairsModel>(typeof(KeyValueLifecycleTests), nameof(KeyValues_DeletePermanentlyAndPurge_RemoveForGood));

    // The model of KeyValues_BulkDeleteAndRestore_ReturnsKeys (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueTwoPairsModel>> BulkDeletions()
        => JsonModels.Read<KeyValueTwoPairsModel>(typeof(KeyValueLifecycleTests), nameof(KeyValues_BulkDeleteAndRestore_ReturnsKeys));

    // The model of KeyValues_NewKeyOverDeleted_ContinuesVersions (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueChangeModel>> Recreations()
        => JsonModels.Read<KeyValueChangeModel>(typeof(KeyValueLifecycleTests), nameof(KeyValues_NewKeyOverDeleted_ContinuesVersions));

    // KV-LIF-01: Delete a key from the row menu and restore it from the Deleted keys.
    // The row menu's Delete asks first (Cancel keeps the key), then moves the key to the Deleted keys for 90 days; there
    // its detail is read-only with the alert "This key is deleted", and Restore brings back the latest version without
    // a new one. The key and its value come from the JSON model (KeyValueLifecycleTests.json).
    [Test]
    [MethodDataSource(nameof(Deletions))]
    [TestCase(164)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_DeleteFromRowMenu_RestoresFromDetail(KeyValuePairModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("a", PlatformData.Slug("value"));
        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);
        var detail = new KeyValueDetail(App, project, model.Key);
        await detail.CloseAsync();

        await Step(1, "Click \"Actions for\" the key, then \"Delete\"");
        await keyValues.RowActionAsync(model.Key, "Delete");
        var delete = keyValues.DeleteDialog(model.Key);
        await delete.ExpectOpenAsync();
        await Expect(delete.Description).ToHaveTextAsync("The key can be restored for 90 days with every version; after that it is removed for good.");

        await Step(2, "Click \"Cancel\"");
        await delete.CancelAsync();
        await Expect(keyValues.Item(model.Key)).ToBeVisibleAsync();

        await Step(3, "Click \"Actions for\" the key, \"Delete\", and confirm \"Delete\"");
        await keyValues.RowActionAsync(model.Key, "Delete");
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast($"'{detail.Key}' deleted")).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf($"'{detail.Key}' deleted")).ToHaveTextAsync(DeletedToastDescription);
        await Expect(keyValues.EmptyState(EmptyActive)).ToBeVisibleAsync();

        await Step(4, "Click \"Deleted\"");
        await keyValues.DeletedButton.ClickAsync();
        await App.ExpectQueryAsync("state", "Deleted");
        await Expect(Page.GetByRole(AriaRole.Columnheader, new() { Name = "Expires", Exact = true })).ToBeVisibleAsync();
        await Expect(keyValues.ItemCell(model.Key, "Updated")).ToHaveTextAsync("in 90 days");

        await Step(5, "Click the key's row");
        await keyValues.OpenItemAsync(model.Key);
        await Expect(detail.DeletedBadge).ToBeVisibleAsync();
        await Expect(detail.DeletedAlert).ToBeVisibleAsync();
        await Expect(detail.DeletedDescription).ToHaveTextAsync("Removed for good in 90 day(s), with every version. Restore it to bring back the latest version.");
        await Expect(detail.Value).ToBeDisabledAsync();
        await Expect(detail.SaveButton).ToHaveCountAsync(0);

        await Step(6, "Click \"Restore\"");
        await detail.RestoreButton.ClickAsync();
        await Expect(App.Toast($"'{detail.Key}' restored")).ToBeVisibleAsync();
        await Expect(detail.DeletedAlert).ToHaveCountAsync(0);
        await Expect(detail.DeletedBadge).ToHaveCountAsync(0);
        await Expect(detail.Value).ToBeEnabledAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Value);
        await Expect(detail.Version).ToHaveTextAsync("v1");

        await Step(7, "Close the detail");
        await detail.CloseAsync();
        await Expect(keyValues.EmptyState(EmptyDeleted)).ToBeVisibleAsync();
        await Expect(Page.GetByText(EmptyDeletedDescription, new() { Exact = true })).ToBeVisibleAsync();

        await Step(8, "Click \"Active\"");
        await keyValues.ActiveButton.ClickAsync();
        await App.ExpectQueryAsync("state", null);
        await Expect(keyValues.Item(model.Key)).ToBeVisibleAsync();
    }

    // KV-LIF-02: Remove keys for good with Delete permanently and Purge.
    // Delete permanently stays disabled until the exact key is typed and removes an active key at once; Purge removes
    // the selected deleted keys once the view's name is typed. Neither key exists afterwards, not even by its URL. The
    // two pairs come from the JSON model (KeyValueLifecycleTests.json).
    [Test]
    [MethodDataSource(nameof(Purges))]
    [TestCase(165)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_DeletePermanentlyAndPurge_RemoveForGood(KeyValueTwoPairsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k1", PlatformData.KeyValueKey());
        Placeholders.Set("k2", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v1", PlatformData.Slug("value"));
        Placeholders.Set("v2", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.First.Key, model.First.Value);
        await new KeyValueDetail(App, project, model.First.Key).CloseAsync();
        await keyValues.CreateAsync(model.Second.Key, model.Second.Value);
        await new KeyValueDetail(App, project, model.Second.Key).CloseAsync();

        await Step(1, "Click \"Actions for\" the first key, then \"Delete permanently\"");
        await keyValues.RowActionAsync(model.First.Key, "Delete permanently");
        var permanent = keyValues.DeletePermanentlyDialog;
        await permanent.ExpectOpenAsync();
        await Expect(permanent.Description).ToHaveTextAsync($"'{model.First.Key}' and every version of it are removed for good; nothing can restore it.");
        await Expect(permanent.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {model.First.Key} to confirm");
        await Expect(permanent.Button("Delete permanently")).ToBeDisabledAsync();

        await Step(2, "Type a wrong text, then the key");
        await permanent.TypeConfirmationAsync(model.First.Key[..^1]);
        await Expect(permanent.Button("Delete permanently")).ToBeDisabledAsync();
        await permanent.TypeConfirmationAsync(model.First.Key);
        await Expect(permanent.Button("Delete permanently")).ToBeEnabledAsync();

        await Step(3, "Click \"Delete permanently\"");
        await permanent.ConfirmAsync("Delete permanently");
        await Expect(App.Toast($"'{model.First.Key}' removed for good")).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.First.Key)).ToHaveCountAsync(0);

        await Step(4, "Click \"Actions for\" the second key, \"Delete\", and confirm \"Delete\"");
        await keyValues.DeleteFromRowMenuAsync(model.Second.Key);

        await Step(5, "Click \"Deleted\", check the second key");
        await keyValues.DeletedButton.ClickAsync();
        await App.ExpectQueryAsync("state", "Deleted");
        await keyValues.SelectKey(model.Second.Key).CheckAsync();
        await Expect(keyValues.Item(model.First.Key)).ToHaveCountAsync(0);
        await Expect(keyValues.BulkSelected(1)).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Restore")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Purge")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Clear selection")).ToBeVisibleAsync();

        await Step(6, "Click \"Purge\", type the view's name, click \"Purge\"");
        await keyValues.BulkActionButton("Purge").ClickAsync();
        var purge = keyValues.PurgeDialog;
        await purge.ExpectOpenAsync();
        await Expect(purge.Description).ToHaveTextAsync("1 deleted key(s) and every version of them are removed for good, before their retention ends.");
        await Expect(purge.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {project.View} to confirm");
        await purge.TypeConfirmationAsync(project.View);
        await purge.ConfirmAsync("Purge");
        await Expect(App.Toast("1 key(s) purged")).ToBeVisibleAsync();
        await Expect(keyValues.EmptyState(EmptyDeleted)).ToBeVisibleAsync();

        await Step(7, "Open both keys by URL");
        foreach (var key in new[] { model.First.Key, model.Second.Key })
        {
            var detail = new KeyValueDetail(App, project, key);
            await detail.OpenAsync();
            await Expect(detail.NotFoundAlert).ToBeVisibleAsync();
            await Expect(detail.NotFoundDescription).ToHaveTextAsync($"The key '{key}' does not exist in view '{project.View}'.");
        }
    }

    // KV-LIF-03: Bulk delete and bulk restore of selected keys.
    // The toolbar appears with a selection and goes with Clear selection; Select all and Delete remove both keys after a
    // confirmation, and in the Deleted keys Select all and Restore bring both back without one. The two pairs come from
    // the JSON model (KeyValueLifecycleTests.json).
    [Test]
    [MethodDataSource(nameof(BulkDeletions))]
    [TestCase(167)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_BulkDeleteAndRestore_ReturnsKeys(KeyValueTwoPairsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k1", PlatformData.KeyValueKey());
        Placeholders.Set("k2", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v1", PlatformData.Slug("value"));
        Placeholders.Set("v2", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.First.Key, model.First.Value);
        await new KeyValueDetail(App, project, model.First.Key).CloseAsync();
        await keyValues.CreateAsync(model.Second.Key, model.Second.Value);
        await new KeyValueDetail(App, project, model.Second.Key).CloseAsync();

        await Step(1, "Check both keys");
        await keyValues.SelectKey(model.First.Key).CheckAsync();
        await keyValues.SelectKey(model.Second.Key).CheckAsync();
        await Expect(keyValues.BulkSelected(2)).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Delete")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Clear selection")).ToBeVisibleAsync();

        await Step(2, "Click \"Clear selection\"");
        await keyValues.BulkActionButton("Clear selection").ClickAsync();
        await Expect(keyValues.BulkActions).ToBeHiddenAsync();
        await Expect(keyValues.SelectKey(model.First.Key)).Not.ToBeCheckedAsync();
        await Expect(keyValues.SelectKey(model.Second.Key)).Not.ToBeCheckedAsync();

        await Step(3, "Check \"Select all\"");

        // Select all is safe here only: the disposable project holds just the test's keys.
        await keyValues.SelectAll.CheckAsync();
        await Expect(keyValues.BulkSelected(2)).ToBeVisibleAsync();

        await Step(4, "Click \"Delete\"");
        await keyValues.BulkActionButton("Delete").ClickAsync();
        var delete = keyValues.BulkDeleteDialog(2);
        await delete.ExpectOpenAsync();
        await Expect(delete.Description).ToHaveTextAsync("Deleted keys can be restored for 90 days, with every version; after that they are removed for good.");

        await Step(5, "Confirm \"Delete\"");
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast("2 key(s) deleted")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActions).ToBeHiddenAsync();
        await Expect(keyValues.EmptyState(EmptyActive)).ToBeVisibleAsync();

        await Step(6, "Click \"Deleted\", check \"Select all\"");
        await keyValues.DeletedButton.ClickAsync();
        await App.ExpectQueryAsync("state", "Deleted");
        await keyValues.SelectAll.CheckAsync();
        await Expect(keyValues.BulkSelected(2)).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Restore")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Purge")).ToBeVisibleAsync();

        await Step(7, "Click \"Restore\"");
        await keyValues.BulkActionButton("Restore").ClickAsync();
        await Expect(App.Toast("2 key(s) restored")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(keyValues.EmptyState(EmptyDeleted)).ToBeVisibleAsync();

        await Step(8, "Click \"Active\"");
        await keyValues.ActiveButton.ClickAsync();
        await App.ExpectQueryAsync("state", null);
        await Expect(keyValues.Item(model.First.Key)).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.Second.Key)).ToBeVisibleAsync();
    }

    // KV-LIF-04: New key over a deleted key continues its versions.
    // New key with the name of a deleted key is no conflict (it sends ExpectedVersion 0, which a deleted key matches):
    // it brings the key back as version 2 with the new value, while version 1 keeps the old value and an expiry, and
    // the Deleted keys are empty again. The key and the two values come from the JSON model
    // (KeyValueLifecycleTests.json).
    [Test]
    [MethodDataSource(nameof(Recreations))]
    [TestCase(168)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_NewKeyOverDeleted_ContinuesVersions(KeyValueChangeModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("a", PlatformData.Slug("value"));
        Placeholders.Set("b", PlatformData.Slug("value"));
        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);
        var detail = new KeyValueDetail(App, project, model.Key);
        await detail.CloseAsync();

        await Step(1, "Click \"Actions for\" the key, \"Delete\", and confirm \"Delete\"");
        await keyValues.DeleteFromRowMenuAsync(model.Key);
        await Expect(App.ToastDescriptionOf($"'{detail.Key}' deleted")).ToHaveTextAsync(DeletedToastDescription);
        await Expect(keyValues.EmptyState(EmptyActive)).ToBeVisibleAsync();

        await Step(2, "Click \"New key\", fill the same key and a new value, click \"Create\"");
        await keyValues.CreateAsync(model.Key, model.NewValue);
        await Expect(detail.Region).ToBeVisibleAsync();
        await Expect(detail.LevelBadge).ToHaveTextAsync("Public");
        await Expect(detail.DeletedBadge).ToHaveCountAsync(0);
        await Expect(detail.Version).ToHaveTextAsync("v2");
        await Expect(detail.Value).ToHaveValueAsync(model.NewValue);
        await Expect(detail.Value).ToBeEnabledAsync();

        await Step(3, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.VersionCells).ToHaveTextAsync(["v2(current)", "v1"]);
        await Expect(versions.Cell(2, "Level")).ToHaveTextAsync("Public");
        await Expect(versions.Cell(2, "Expires")).ToHaveTextAsync("—");
        await Expect(versions.Cell(1, "Level")).ToHaveTextAsync("Public");
        await Expect(versions.Cell(1, "Expires")).ToHaveTextAsync(Digit());

        await Step(4, "Click \"View\" on v1");
        await versions.ViewButton(1).ClickAsync();
        await Expect(versions.VersionCard(1)).ToBeVisibleAsync();
        await Expect(versions.VersionValue(1)).ToHaveTextAsync(model.Value);

        await Step(5, "Close the detail");
        await detail.CloseAsync();
        await Expect(keyValues.ItemCell(model.Key, "Version")).ToHaveTextAsync("v2");

        await Step(6, "Click \"Deleted\"");
        await keyValues.DeletedButton.ClickAsync();
        await Expect(keyValues.EmptyState(EmptyDeleted)).ToBeVisibleAsync();
        await Expect(Page.GetByText(EmptyDeletedDescription, new() { Exact = true })).ToBeVisibleAsync();
    }

    // A date in the Expires column of an older version.
    [GeneratedRegex(@"\d")]
    private static partial Regex Digit();
}
