using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// List: the values store's list, in a disposable project, because the list loads only the first page of a view (1,000
// keys on a live target, by key) and a shared view grows with every run. The search over keys and public values in the
// browser, the level filter on the server and the query the detail keeps, the row menu (Open, Copy key, Copy binding,
// Reveal), and the context switcher dropping the key, the selection and the secrets opt-in of Export.
[Area(Area.KeyValues)]
public sealed class KeyValueListTests : PlatformTest
{
    // The model of KeyValues_SearchAndLevelFilter_NarrowTheList (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePublicAndSecretModel>> Searches()
        => JsonModels.Read<KeyValuePublicAndSecretModel>(typeof(KeyValueListTests), nameof(KeyValues_SearchAndLevelFilter_NarrowTheList));

    // The model of KeyValues_RowMenu_CopiesAndOpens (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePublicAndSecretModel>> RowMenus()
        => JsonModels.Read<KeyValuePublicAndSecretModel>(typeof(KeyValueListTests), nameof(KeyValues_RowMenu_CopiesAndOpens));

    // The model of KeyValues_SwitchProject_DropsKeySelectionAndOptIn (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePairModel>> Switches()
        => JsonModels.Read<KeyValuePairModel>(typeof(KeyValueListTests), nameof(KeyValues_SwitchProject_DropsKeySelectionAndOptIn));

    // KV-LST-01: Search, level filter and the query kept by the detail.
    // The search narrows the list to keys and public values that contain the text (never a secret value, so the
    // secret's value finds nothing and the empty state offers no New key); the level filter lists only the keys of a
    // level and keeps its API name in the URL; a detail opened from a search keeps ?q in its tabs and when it closes.
    // The two pairs and the secret's level come from the JSON model (KeyValueListTests.json).
    [Test]
    [MethodDataSource(nameof(Searches))]
    [TestCase(129)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_SearchAndLevelFilter_NarrowTheList(KeyValuePublicAndSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k1", PlatformData.KeyValueKey());
        Placeholders.Set("k2", PlatformData.KeyValueKey());
        Placeholders.Set("u", PlatformData.Slug("value"));
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Public.Key, model.Public.Value);
        var detail = new KeyValueDetail(App, project, model.Public.Key);
        await detail.CloseAsync();
        await keyValues.CreateSecretAsync(model.Secret.Key, model.Secret.Value, model.Level);
        await new KeyValueDetail(App, project, model.Secret.Key).CloseAsync();
        await Expect(keyValues.ListCounter).ToHaveTextAsync("2 of 2");

        await Step(1, "Type the public key into \"Search\"");
        await keyValues.SearchAsync(model.Public.Key);
        await Expect(keyValues.Item(model.Public.Key)).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.Secret.Key)).ToHaveCountAsync(0);
        await Expect(keyValues.ListCounter).ToHaveTextAsync("1 of 2");

        await Step(2, "Search the public value");
        await keyValues.SearchAsync(model.Public.Value);
        await Expect(keyValues.Item(model.Public.Key)).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.Secret.Key)).ToHaveCountAsync(0);
        await Expect(keyValues.ListCounter).ToHaveTextAsync("1 of 2");

        await Step(3, "Search the secret value");
        await keyValues.SearchAsync(model.Secret.Value);
        await Expect(keyValues.EmptyState("No key matches the search")).ToBeVisibleAsync();
        await Expect(keyValues.EmptyStateBlock("No key matches the search").GetByRole(AriaRole.Button, new() { Name = "New key", Exact = true })).ToHaveCountAsync(0);
        await Expect(keyValues.ListCounter).ToHaveTextAsync("0 of 2");

        await Step(4, "Clear the search, pick \"Standard\" in \"Level filter\"");
        await keyValues.SearchAsync(string.Empty);
        await keyValues.FilterLevelAsync(model.Level);
        await Expect(keyValues.Item(model.Secret.Key)).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.Public.Key)).ToHaveCountAsync(0);
        await Expect(keyValues.ListCounter).ToHaveTextAsync("1 of 1");

        await Step(5, "Pick \"All levels\" in \"Level filter\"");
        await keyValues.FilterLevelAsync("All levels");
        await Expect(keyValues.Item(model.Public.Key)).ToBeVisibleAsync();
        await Expect(keyValues.Item(model.Secret.Key)).ToBeVisibleAsync();
        await Expect(keyValues.ListCounter).ToHaveTextAsync("2 of 2");

        await Step(6, "Search the public key, open its row");
        await keyValues.SearchAsync(model.Public.Key);
        await keyValues.OpenItemAsync(model.Public.Key);
        await App.ExpectQueryAsync("q", model.Public.Key);
        await Expect(detail.Region).ToBeVisibleAsync();

        await Step(7, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        await App.ExpectQueryAsync("q", model.Public.Key);

        await Step(8, "Close the detail");
        await detail.CloseAsync();
        await App.ExpectQueryAsync("q", model.Public.Key);
        await Expect(keyValues.Search).ToHaveValueAsync(model.Public.Key);
        await Expect(detail.Region).ToBeHiddenAsync();
    }

    // KV-LST-02: The row menu copies the key and the binding and opens the detail.
    // A public key's menu offers Open, the two copies and the deletes, without Reveal; the copies toast and put the key
    // and its binding "@<key>" into the clipboard, and Open opens the detail. A secret's menu has Reveal, which only
    // opens the detail: the value stays masked. The two pairs and the secret's level come from the JSON model
    // (KeyValueListTests.json).
    [Test]
    [MethodDataSource(nameof(RowMenus))]
    [TestCase(131)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_RowMenu_CopiesAndOpens(KeyValuePublicAndSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s", PlatformData.KeyValueKey());
        await InstallClipboardRecorderAsync();
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v", PlatformData.Slug("value"));
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Public.Key, model.Public.Value);
        var detail = new KeyValueDetail(App, project, model.Public.Key);
        await detail.CloseAsync();
        await keyValues.CreateSecretAsync(model.Secret.Key, model.Secret.Value, model.Level);
        var secretDetail = new KeyValueDetail(App, project, model.Secret.Key);
        await secretDetail.CloseAsync();

        await Step(1, "Click \"Actions for\" the key");
        var items = await keyValues.OpenRowMenuAsync(model.Public.Key);
        await Expect(items).ToHaveTextAsync(["Open", "Copy key", "Copy binding", "Delete", "Delete permanently"]);
        await Expect(keyValues.RowMenuItem("Reveal")).ToHaveCountAsync(0);

        await Step(2, "Click \"Copy key\"");
        await keyValues.RowMenuItem("Copy key").ClickAsync();
        await Expect(App.Toast("Key copied")).ToBeVisibleAsync();
        await WaitForCopiedTextAsync(detail.Key);

        await Step(3, "Click \"Actions for\" the key, then \"Copy binding\"");
        await keyValues.RowActionAsync(model.Public.Key, "Copy binding");
        await Expect(App.Toast($"Binding @{detail.Key} copied")).ToBeVisibleAsync();
        await WaitForCopiedTextAsync($"@{detail.Key}");

        await Step(4, "Click \"Actions for\" the key, then \"Open\"");
        await keyValues.RowActionAsync(model.Public.Key, "Open");
        await App.ExpectAtAsync(project.KeyValue(model.Public.Key));
        await Expect(detail.Region).ToBeVisibleAsync();

        await Step(5, "Close the detail, click \"Actions for\" the secret");
        await detail.CloseAsync();
        await keyValues.OpenRowMenuAsync(model.Secret.Key);
        await Expect(keyValues.RowMenuItem("Reveal")).ToBeVisibleAsync();

        await Step(6, "Click \"Reveal\"");
        await keyValues.RowMenuItem("Reveal").ClickAsync();
        await App.ExpectAtAsync(project.KeyValue(model.Secret.Key));
        await Expect(secretDetail.Region).ToBeVisibleAsync();
        await Expect(secretDetail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(secretDetail.RevealButton).ToBeVisibleAsync();
        await Expect(secretDetail.HideButton).ToHaveCountAsync(0);
    }

    // KV-LST-03: Switching the project drops the key, the selection and the secrets opt-in.
    // With a key selected, "Include secret values" checked and a detail open, a switch to the target's project lands
    // on its default view's values store without the key, a query, the detail or the selection, and Export's opt-in is
    // unchecked; back in the disposable project the key is listed and not selected. The key and its value come from the
    // JSON model (KeyValueListTests.json).
    [Test]
    [MethodDataSource(nameof(Switches))]
    [TestCase(134)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_SwitchProject_DropsKeySelectionAndOptIn(KeyValuePairModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v", PlatformData.Slug("value"));
        var model = Fill(declared);
        var target = AppRoutes.For(Target) with { View = AppRoutes.DefaultView };

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);
        var detail = new KeyValueDetail(App, project, model.Key);
        await detail.CloseAsync();

        await Step(1, "Check the key");
        await keyValues.SelectKey(model.Key).CheckAsync();
        await Expect(keyValues.BulkSelected(1)).ToBeVisibleAsync();

        await Step(2, "Click \"Export\", then \"Include secret values\"");
        var export = new KeyValueExportMenu(App);
        await export.OpenAsync();
        await export.IncludeSecretValues.ClickAsync();
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(export.Menu).ToBeVisibleAsync();

        await Step(3, "Press Escape, click the key's row");
        await export.CloseAsync();
        await keyValues.OpenItemAsync(model.Key);
        await Expect(detail.Region).ToBeVisibleAsync();
        await Expect(SelectedText(1)).ToBeVisibleAsync();

        await Step(4, "Pick the target project in the context switcher");

        // While the switcher's menu closes the page is aria-hidden: the detail and the selection are found without
        // their roles.
        await new ContextSwitcher(App, project).PickProjectAsync(target.Project);
        await App.ExpectAtAsync(target.KeyValues);
        await ExpectNoListQueryAsync();
        await Expect(detail.Panel.Root).ToHaveCountAsync(0);
        await Expect(SelectedText(1)).ToHaveCountAsync(0);

        await Step(5, "Click \"Export\"");
        await export.OpenAsync();
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "false");
        await export.CloseAsync();

        await Step(6, "Pick the disposable project in the context switcher");
        await new ContextSwitcher(App, target).PickProjectAsync(project.Project);
        await App.ExpectAtAsync(project.KeyValues);
        await Expect(keyValues.Item(model.Key)).ToBeVisibleAsync();
        await Expect(keyValues.SelectKey(model.Key)).Not.ToBeCheckedAsync();
    }

    // "<n> selected" of the Bulk actions toolbar, by its text only.
    private ILocator SelectedText(int count)
    {
        return Page.GetByText($"{count} selected", new() { Exact = true });
    }

    // The URL has no query of the list (q, level, state) or any other, but the mock's scenario.
    private async Task ExpectNoListQueryAsync()
    {
        try
        {
            await Page.WaitForFunctionAsync(
                "() => [...new URLSearchParams(location.search).keys()].every(name => name === 'mock-scenario')",
                null,
                new() { PollingInterval = 100 });
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException($"The URL kept a query after the switch: {Page.Url}.", exception);
        }
    }
}
