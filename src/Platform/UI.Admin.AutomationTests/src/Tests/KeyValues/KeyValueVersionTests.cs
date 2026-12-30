using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Versions: the Versions tab of a key value, loaded only when it opens, View and Compare of a JSON value edited in the
// code editor, and Reveal and Compare of secret versions (each fetched on request, never cached).
[Area(Area.KeyValues)]
public sealed partial class KeyValueVersionTests : PlatformTest
{
    // The model of KeyValues_JsonVersions_LoadOnDemandAndCompare (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueJsonVersionsModel>> JsonVersions()
        => JsonModels.Read<KeyValueJsonVersionsModel>(typeof(KeyValueVersionTests), nameof(KeyValues_JsonVersions_LoadOnDemandAndCompare));

    // The model of KeyValues_SecretVersions_RevealAndCompare (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueSecretChangeModel>> SecretVersions()
        => JsonModels.Read<KeyValueSecretChangeModel>(typeof(KeyValueVersionTests), nameof(KeyValues_SecretVersions_RevealAndCompare));

    // KV-VER-01: A JSON value edited in the code editor: versions load on demand, View and Compare.
    // A JSON key value is edited in the code editor and saved with Ctrl/Cmd+S; its versions are requested only when the
    // Versions tab opens. View shows version 1, Compare shows the changed line of version 2 and, for version 1, the
    // addition over the empty version 0; the Value tab keeps the saved document. The key, the content type and the two
    // documents come from the JSON model (KeyValueVersionTests.json).
    [Test]
    [MethodDataSource(nameof(JsonVersions))]
    [TestCase(126)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_JsonVersions_LoadOnDemandAndCompare(KeyValueJsonVersionsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        var model = Fill(declared);
        var disabled = model.Value.ToJsonString();
        var enabled = model.NewValue.ToJsonString();
        await InstallRequestRecorderAsync();

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store, create a key with the content type \"JSON\"");
        await keyValues.OpenAsync();
        await keyValues.CreateWithContentTypeAsync(model.Key, disabled, model.ContentType);

        var detail = new KeyValueDetail(App, Routes, model.Key);
        await Expect(detail.ContentType).ToHaveTextAsync("application/json");
        await detail.JsonEditor.ExpectTextAsync(disabled);
        await Expect(detail.Value).ToHaveCountAsync(0);

        await Step(2, "Replace the editor's text");
        await detail.JsonEditor.ReplaceAsync(enabled);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();

        await Step(3, "Press Ctrl+S in the editor");
        await detail.JsonEditor.PressSaveAsync();
        await Expect(App.Toast("Saved as version 2")).ToBeVisibleAsync();
        await ExpectVersionListRequestsAsync(detail.Key, 0);

        await Step(4, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.Table).ToBeVisibleAsync();
        await ExpectVersionListRequestsAsync(detail.Key, 1);
        await Expect(versions.Headers).ToHaveTextAsync(["Version", "Level", "Author", "Created", "Expires", string.Empty]);
        await Expect(versions.Cell(2, "Version")).ToHaveTextAsync("v2(current)");
        await Expect(versions.Cell(2, "Expires")).ToHaveTextAsync("—");
        await Expect(versions.Cell(1, "Version")).ToHaveTextAsync("v1");
        await Expect(versions.Cell(1, "Expires")).ToHaveTextAsync(Digit());

        await Step(5, "Click \"View\" on v1");
        await versions.ViewButton(1).ClickAsync();
        await Expect(versions.VersionValue(1)).ToHaveTextAsync(disabled);

        await Step(6, "Click \"Compare\" on v2");
        await versions.CompareButton(2).ClickAsync();
        await Expect(versions.VersionCard(1)).ToBeHiddenAsync();
        await Expect(versions.CompareCard(1, 2)).ToBeVisibleAsync();
        await Expect(versions.DiffLine(1, 2, '−', disabled)).ToBeVisibleAsync();
        await Expect(versions.DiffLine(1, 2, '+', enabled)).ToBeVisibleAsync();

        await Step(7, "Click \"Compare\" on v1");
        await versions.CompareButton(1).ClickAsync();
        await Expect(versions.CompareCard(0, 1)).ToBeVisibleAsync();
        await Expect(versions.DiffLine(0, 1, '+', disabled)).ToBeVisibleAsync();

        await Step(8, "Click \"Close the comparison\", then \"Value\"");
        await versions.CloseComparisonButton.ClickAsync();
        await Expect(versions.CompareCard(0, 1)).ToBeHiddenAsync();
        await detail.OpenValueAsync();
        await detail.JsonEditor.ExpectTextAsync(enabled);
    }

    // KV-VER-02: Reveal and compare secret versions.
    // The versions of a Standard secret (created, then Set new value) are masked until a version's Reveal or Compare,
    // which shows that version's value or the change between the two; the Value tab stays masked afterwards. The key,
    // the two values and their level come from the JSON model (KeyValueVersionTests.json).
    [Test]
    [MethodDataSource(nameof(SecretVersions))]
    [TestCase(127)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_SecretVersions_RevealAndCompare(KeyValueSecretChangeModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s1", PlatformData.Slug("secret"));
        Placeholders.Set("s2", PlatformData.Slug("secret"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateSecretAsync(model.Key, model.Value, model.Level);

        var detail = new KeyValueDetail(App, Routes, model.Key);
        await detail.SetNewValueAsync(model.NewValue, 2);

        await Step(1, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.Cell(2, "Version")).ToHaveTextAsync("v2(current)");
        await Expect(versions.Cell(1, "Version")).ToHaveTextAsync("v1");
        foreach (var version in new[] { 2, 1 })
        {
            await Expect(versions.Cell(version, "Level")).ToHaveTextAsync(model.Level);
            await Expect(versions.RevealButton(version)).ToBeVisibleAsync();
            await Expect(versions.CompareButton(version)).ToBeVisibleAsync();
        }

        await Expect(detail.Containing(model.Value)).ToHaveCountAsync(0);
        await Expect(detail.Containing(model.NewValue)).ToHaveCountAsync(0);

        await Step(2, "Click \"Reveal\" on v1");
        await versions.RevealButton(1).ClickAsync();
        await Expect(versions.VersionValue(1)).ToHaveTextAsync(model.Value);

        await Step(3, "Click \"Close the version\"");
        await versions.CloseVersionButton.ClickAsync();
        await Expect(versions.VersionCard(1)).ToBeHiddenAsync();

        await Step(4, "Click \"Compare\" on v2");
        await versions.CompareButton(2).ClickAsync();
        await Expect(versions.CompareCard(1, 2)).ToBeVisibleAsync();
        await Expect(versions.DiffLine(1, 2, '−', model.Value)).ToBeVisibleAsync();
        await Expect(versions.DiffLine(1, 2, '+', model.NewValue)).ToBeVisibleAsync();

        await Step(5, "Click \"Close the comparison\", then \"Value\"");
        await versions.CloseComparisonButton.ClickAsync();
        await Expect(versions.CompareCard(1, 2)).ToBeHiddenAsync();
        await detail.OpenValueAsync();
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
    }

    // The page fetched the list of the key's versions (GET …/key-values/<key>/versions, not a version or a diff below
    // it) that often since its load: the fetch recorder sees what the app sends, also where MSW's service worker
    // answers.
    private Task ExpectVersionListRequestsAsync(string key, int expected)
    {
        var path = $"/key-values/{key}/versions";
        return Verify(
            $"the page sent {(expected == 0 ? "no" : expected)} GET …{path} since its load",
            async () =>
            {
                var gets = (await RecordedRequestsAsync())
                    .Where(request => request.Method == "GET" && request.Path.EndsWith(path, StringComparison.Ordinal));
                await Assert.That(gets.Count()).IsEqualTo(expected);
            });
    }

    [GeneratedRegex(@"\d")]
    private static partial Regex Digit();
}
