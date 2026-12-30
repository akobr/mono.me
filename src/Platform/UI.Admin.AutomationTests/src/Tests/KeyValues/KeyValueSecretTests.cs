using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Secrets: server-side secrets and their protection. Reveal, Hide and the secret's copy, the re-mask after 60
// seconds, Set new value and a change to Public, Change protection to HSM, a HYOK value encrypted in the browser for
// a recipient, and bulk Change protection with a key it cannot change. The cases that need a level outside the
// default policy (Public and Standard) or a policy change run in a disposable project.
[Area(Area.KeyValues)]
public sealed partial class KeyValueSecretTests : PlatformTest
{
    // The warning toast of the secret's copy button.
    private const string SecretCopiedTitle = "The clipboard contains a secret";

    // The warning toast of the bulk Change protection of KV-SEC-06; its description lists "<key>: <message>".
    private const string NotDoneTitle = "1 of 2 keys were not done";

    // The model of KeyValues_StandardSecret_RevealsCopiesAndHides (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueSecretModel>> Reveals()
        => JsonModels.Read<KeyValueSecretModel>(typeof(KeyValueSecretTests), nameof(KeyValues_StandardSecret_RevealsCopiesAndHides));

    // The model of KeyValues_RevealedSecret_MasksAfterSixtySeconds (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueSecretModel>> Remasks()
        => JsonModels.Read<KeyValueSecretModel>(typeof(KeyValueSecretTests), nameof(KeyValues_RevealedSecret_MasksAfterSixtySeconds));

    // The model of KeyValues_SetNewSecretValue_SavesAndMakesPublic (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueSecretToPublicModel>> NewValues()
        => JsonModels.Read<KeyValueSecretToPublicModel>(typeof(KeyValueSecretTests), nameof(KeyValues_SetNewSecretValue_SavesAndMakesPublic));

    // The model of KeyValues_ChangeProtectionToHsm_KeepsValue (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueLevelMoveModel>> LevelMoves()
        => JsonModels.Read<KeyValueLevelMoveModel>(typeof(KeyValueSecretTests), nameof(KeyValues_ChangeProtectionToHsm_KeepsValue));

    // The model of KeyValues_HyokValue_EncryptsInBrowser (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueHyokModel>> HyokValues()
        => JsonModels.Read<KeyValueHyokModel>(typeof(KeyValueSecretTests), nameof(KeyValues_HyokValue_EncryptsInBrowser));

    // The model of KeyValues_BulkChangeProtection_KeepsFailedSelected (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePublicAndSecretModel>> BulkLevelMoves()
        => JsonModels.Read<KeyValuePublicAndSecretModel>(typeof(KeyValueSecretTests), nameof(KeyValues_BulkChangeProtection_KeepsFailedSelected));

    // KV-SEC-01: Create a Standard secret, reveal, copy and hide it.
    // A Standard secret is masked in its detail until Reveal, which shows it for 60 seconds with a copy button that
    // warns about the secret in the clipboard; Hide and a page load mask it again, and the value is never on the page
    // while masked. The secret and its level come from the JSON model (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(Reveals))]
    [TestCase(84)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_StandardSecret_RevealsCopiesAndHides(KeyValueSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s", PlatformData.Slug("secret"));
        var model = Fill(declared);

        // The check of the copied text names the text: as a secret of the test it is *** there and in every report.
        Scope.AddSecret(model.Value);
        await InstallClipboardRecorderAsync();

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store, click \"New key\", switch \"Secret\" on and pick \"Standard\" in \"Level\"");
        await keyValues.OpenAsync();
        await keyValues.OpenNewKeyAsync();
        await keyValues.NewKeySecret.SetCheckedAsync(true);
        await App.PickOptionAsync(keyValues.NewKeyLevel, model.Level);
        await Expect(keyValues.NewKeyText("Encrypted in the database with a software key of the project in Azure Key Vault.")).ToBeVisibleAsync();

        await Step(2, "Fill \"Key\" and \"Value\", click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.Value);
        await keyValues.CreateButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.KeyValue(model.Key));

        var detail = new KeyValueDetail(App, Routes, model.Key);
        await Expect(detail.LevelBadge).ToHaveTextAsync(model.Level);
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(detail.Containing(model.Value)).ToHaveCountAsync(0);
        await Expect(detail.RevealButton).ToBeVisibleAsync();
        await Expect(detail.SetNewValueButton).ToBeVisibleAsync();
        await Expect(detail.SecretCopyButton).ToHaveCountAsync(0);

        await Step(3, "Click \"Reveal\"");
        var revealed = await detail.RevealAsync();
        await Because("the value of the secret is shown");
        await Expect(revealed).ToHaveTextAsync(model.Value);
        await Expect(detail.MaskedAgainHint).ToBeVisibleAsync();
        await Expect(detail.HideButton).ToBeVisibleAsync();
        await Expect(detail.SecretCopyButton).ToBeVisibleAsync();

        await Step(4, "Click the value's \"Copy to clipboard\"");
        await detail.SecretCopyButton.ClickAsync();
        await Expect(App.Toast(SecretCopiedTitle)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(SecretCopiedTitle)).ToHaveTextAsync("Paste it where it belongs, then clear the clipboard.");
        await Because("the page copied the value of the secret");
        await WaitForCopiedTextAsync(model.Value);

        await Step(5, "Click \"Hide\"");
        await detail.HideButton.ClickAsync();
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(detail.Containing(model.Value)).ToHaveCountAsync(0);
        await Expect(detail.RevealButton).ToBeVisibleAsync();
        await Expect(detail.MaskedAgainHint).ToBeHiddenAsync();
        await Expect(detail.SecretCopyButton).ToHaveCountAsync(0);

        await Step(6, "Reload the page");
        await detail.OpenAsync();
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(App.Page.GetByText(model.Value)).ToHaveCountAsync(0);
    }

    // KV-SEC-02: A revealed secret is masked again after 60 seconds.
    // With the page's clock under the test's control, a revealed Standard secret is still shown after 59 seconds and
    // masked again, with Reveal back, after 61. The secret and its level come from the JSON model
    // (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(Remasks))]
    [TestCase(85)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_RevealedSecret_MasksAfterSixtySeconds(KeyValueSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s", PlatformData.Slug("secret"));
        var model = Fill(declared);
        await Page.Clock.InstallAsync();

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateSecretAsync(model.Key, model.Value, model.Level);

        await Step(1, "Pause the page clock, then click \"Reveal\"");

        // The clock is paused (a second ahead of the page's time) before Reveal, so the 60-second timer counts only the
        // fast-forwards, not the real time of the reveal's round trips and of the assertions (the reveal itself, a fetch
        // and Vue's microtasks, needs no timer).
        var detail = new KeyValueDetail(App, Routes, model.Key);
        var now = await Page.EvaluateAsync<long>("() => Date.now()");
        await Page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds(now + 1000).UtcDateTime);
        var revealed = await detail.RevealAsync();
        await Expect(revealed).ToHaveTextAsync(model.Value);
        await Expect(detail.MaskedAgainHint).ToBeVisibleAsync();

        await Step(2, "Fast-forward the clock by 59 seconds");
        await Page.Clock.FastForwardAsync("00:59");
        await Expect(detail.SecretValue).ToHaveTextAsync(model.Value);

        await Step(3, "Fast-forward the clock by 2 more seconds");
        await Page.Clock.FastForwardAsync("00:02");
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(detail.RevealButton).ToBeVisibleAsync();
        await Expect(detail.MaskedAgainHint).ToBeHiddenAsync();
    }

    // KV-SEC-03: Set a new value for a secret, then make it public.
    // Set new value opens a level and a value (Cancel drops them); a save makes a masked version 2. A change of the
    // level to Public warns that the secret becomes public, and its save turns the key into a public value in the
    // textbox; the older versions keep their Standard level. The key, the three values and the two levels come from the
    // JSON model (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(NewValues))]
    [TestCase(86)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_SetNewSecretValue_SavesAndMakesPublic(KeyValueSecretToPublicModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s1", PlatformData.Slug("secret"));
        Placeholders.Set("s2", PlatformData.Slug("secret"));
        Placeholders.Set("p", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateSecretAsync(model.Key, model.Value, model.Level);

        var detail = new KeyValueDetail(App, Routes, model.Key);

        await Step(1, "Click \"Set new value\"");
        await detail.SetNewValueButton.ClickAsync();
        await Expect(detail.Text("New level")).ToBeVisibleAsync();
        await Expect(detail.NewLevel).ToHaveTextAsync(model.Level);
        await Expect(detail.NewValue).ToBeVisibleAsync();
        await Expect(detail.CancelButton).ToBeVisibleAsync();
        await Expect(detail.SaveButton).ToBeDisabledAsync();

        await Step(2, "Type a new value into \"New value\", then click \"Cancel\"");
        await detail.NewValue.FillAsync(model.NewValue);
        await Expect(detail.UnsavedChanges).ToBeVisibleAsync();
        await detail.CancelButton.ClickAsync();
        await Expect(detail.NewLevel).ToBeHiddenAsync();
        await Expect(detail.NewValue).ToBeHiddenAsync();
        await Expect(detail.SetNewValueButton).ToBeVisibleAsync();

        await Step(3, "Click \"Set new value\", type a new value, click \"Save\"");
        await detail.SetNewValueAsync(model.NewValue, 2);
        await Expect(detail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(detail.Version).ToHaveTextAsync("v2");

        await Step(4, "Click \"Reveal\"");
        var revealed = await detail.RevealAsync();
        await Expect(revealed).ToHaveTextAsync(model.NewValue);

        await Step(5, "Click \"Set new value\", pick \"Public\" in \"New level\"");
        await detail.SetNewValueButton.ClickAsync();
        await App.PickOptionAsync(detail.NewLevel, model.NewLevel);
        await Expect(detail.Text($"Older versions keep their {model.Level} level until they expire. The secret becomes public for every reader.")).ToBeVisibleAsync();

        await Step(6, "Type a public value into \"New value\", click \"Save\"");
        await detail.NewValue.FillAsync(model.PublicValue);
        await detail.SaveAsync(3);
        await Expect(detail.LevelBadge).ToHaveTextAsync(model.NewLevel);
        await Expect(detail.Value).ToHaveValueAsync(model.PublicValue);
        await Expect(detail.RevealButton).ToHaveCountAsync(0);
        await Expect(detail.SetNewValueButton).ToHaveCountAsync(0);

        await Step(7, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.Cell(3, "Version")).ToHaveTextAsync("v3(current)");
        await Expect(versions.Cell(3, "Level")).ToHaveTextAsync(model.NewLevel);
        await Expect(versions.ViewButton(3)).ToBeVisibleAsync();
        foreach (var version in new[] { 2, 1 })
        {
            await Expect(versions.Cell(version, "Level")).ToHaveTextAsync(model.Level);
            await Expect(versions.RevealButton(version)).ToBeVisibleAsync();
        }
    }

    // KV-SEC-04: Change the protection of a secret to HSM.
    // In a disposable project that allows HSM, a Standard secret moves to HSM through Change protection: a new version
    // with the same value, while version 1 keeps Standard, so the comparison of the two finds no difference. Where the
    // deployment doesn't offer HSM or the plan of the organization doesn't include it, the test is skipped with the reason.
    // The secret and the two levels come from the JSON model (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(LevelMoves))]
    [TestCase(87)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_ChangeProtectionToHsm_KeepsValue(KeyValueLevelMoveModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("s", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();

        await new ProjectSettingsPage(App, project).OpenAsync("secrets");
        await new AllowedLevelsCard(App, project).AllowLevelOrSkipAsync(model.NewLevel);

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateSecretAsync(model.Key, model.Value, model.Level);

        var detail = new KeyValueDetail(App, project, model.Key);

        await Step(1, "Look at the level");
        await Expect(detail.LevelBadge).ToHaveTextAsync(model.Level);
        await Expect(detail.ChangeProtectionButton).ToBeVisibleAsync();

        await Step(2, "Click \"Change protection\"");
        await detail.ChangeProtectionButton.ClickAsync();
        await Expect(detail.MoveTo(model.NewLevel)).ToBeVisibleAsync();
        await Expect(detail.MoveTo(model.Level)).ToHaveCountAsync(0);

        await Step(3, "Click \"Move to HSM\"");
        await detail.MoveTo(model.NewLevel).ClickAsync();
        var move = detail.MoveDialog(model.NewLevel);
        await move.ExpectOpenAsync();
        await Expect(move.Description).ToHaveTextAsync("The value is encrypted again under the new level as a new version. Older versions keep their previous level until they expire.");

        await Step(4, "Click \"Change protection\" in the dialog");
        await move.ConfirmAsync("Change protection");
        await Expect(App.Toast($"'{detail.Key}' is {model.NewLevel} now")).ToBeVisibleAsync();
        await Expect(detail.LevelBadge).ToHaveTextAsync(model.NewLevel);
        await Expect(detail.Version).ToHaveTextAsync("v2");

        await Step(5, "Click \"Reveal\"");
        var revealed = await detail.RevealAsync();
        await Expect(revealed).ToHaveTextAsync(model.Value);

        await Step(6, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.Cell(2, "Version")).ToHaveTextAsync("v2(current)");
        await Expect(versions.Cell(2, "Level")).ToHaveTextAsync(model.NewLevel);
        await Expect(versions.Cell(1, "Level")).ToHaveTextAsync(model.Level);

        await Step(7, "Click \"Compare\" on v2");
        await versions.CompareButton(2).ClickAsync();
        await Expect(versions.CompareCard(1, 2)).ToBeVisibleAsync();
        await Expect(versions.CompareCard(1, 2).GetByText("No differences.", new() { Exact = true })).ToBeVisibleAsync();
    }

    // KV-SEC-05: A HYOK value is encrypted in the browser for the recipients.
    // In a disposable project with a recipient (a real 3072-bit RSA key as JWK) and HYOK allowed, a HYOK value leaves
    // the browser only encrypted: the create's PUT carries Protection Hyok without the plaintext, the detail shows the
    // recipient instead of the value, a new value is encrypted the same way, and the versions offer no View, Reveal or
    // Compare. The key, the two values, the level and the recipient come from the JSON model
    // (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(HyokValues))]
    [TestCase(89)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_HyokValue_EncryptsInBrowser(KeyValueHyokModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        const string oneRecipient = "Encrypted in your browser for 1 recipient(s).";
        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("h", PlatformData.Slug("hyok"));
        Placeholders.Set("h2", PlatformData.Slug("hyok"));
        Placeholders.Set("r", PlatformData.RecipientId());
        await InstallRequestRecorderAsync();
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.Title());
        Placeholders.Set("jwk", PlatformData.RsaPublicJwk());
        var model = Fill(declared);

        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync("secrets");
        await settings.AddRecipientAsync(model.Recipient.Name, model.Recipient.Id, model.Recipient.PublicKey);
        await settings.AllowLevelAsync(model.Level);
        await settings.SaveSecretsPolicyAsync();

        var keyValues = new KeyValuesPage(App, project);

        await Step(1, "Open the values store, click \"New key\", switch \"Secret\" on and pick \"HYOK\" in \"Level\"");
        await keyValues.OpenAsync();
        await keyValues.OpenNewKeyAsync();
        await keyValues.NewKeySecret.SetCheckedAsync(true);
        await App.PickOptionAsync(keyValues.NewKeyLevel, model.Level);
        await Expect(keyValues.NewKeyText(oneRecipient)).ToBeVisibleAsync();

        await Step(2, "Fill \"Key\" and \"Value\", click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.Value);
        await keyValues.CreateButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(project.KeyValue(model.Key));

        var detail = new KeyValueDetail(App, project, model.Key);
        await Expect(detail.LevelBadge).ToHaveTextAsync(model.Level);
        await Expect(detail.ClientEncryptedAlert).ToBeVisibleAsync();
        await Expect(detail.ClientEncryptedDescription).ToHaveTextAsync("The platform stores a document encrypted for 1 recipient(s) and cannot read it. Only the holder of a recipient's private key decrypts it.");
        await Expect(detail.Text(model.Recipient.Id)).ToBeVisibleAsync();

        await Step(3, "Read the recorded PUT of the create, then look at the detail");
        var level = ProtectionLevels.ApiName(model.Level);
        var puts = (await RecordedRequestsAsync())
            .Where(request => request.Method == "PUT" && request.Path.EndsWith($"/key-values/{detail.Key}", StringComparison.Ordinal))
            .ToList();
        await Verify($"the page sent exactly one PUT …/key-values/{detail.Key}", async () => await Assert.That(puts.Count).IsEqualTo(1));

        // The errors never show the body, which holds the plain value when the check of it fails.
        var body = puts[0].Body ?? string.Empty;
        await Verify($"the body of the PUT has \"Protection\": \"{level}\"", async () => await Assert.That(JsonNode.Parse(body)?["Protection"]?.GetValue<string>()).IsEqualTo(level));
        await Verify("the body of the PUT does not hold the plain value", async () => await Assert.That(body.Contains(model.Value, StringComparison.Ordinal)).IsFalse());
        await Expect(App.Page.GetByText(model.Value)).ToHaveCountAsync(0);
        await Expect(detail.RevealButton).ToHaveCountAsync(0);
        await Expect(detail.ChangeProtectionButton).ToHaveCountAsync(0);

        await Step(4, "Click \"Set new value\"");
        await detail.SetNewValueButton.ClickAsync();
        await Expect(detail.NewLevel).ToHaveTextAsync(model.Level);
        await Expect(detail.Text(oneRecipient)).ToBeVisibleAsync();

        await Step(5, "Type a new value into \"New value\", click \"Save\"");
        await detail.NewValue.FillAsync(model.NewValue);
        await detail.SaveAsync(2);

        await Step(6, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        var versions = detail.Versions;
        await Expect(versions.ClientEncryptedNotice).ToBeVisibleAsync();
        await Expect(versions.VersionCells).ToHaveTextAsync(["v2(current)", "v1"]);
        await Expect(versions.Cell(2, "Level")).ToHaveTextAsync(model.Level);
        await Expect(versions.Cell(1, "Level")).ToHaveTextAsync(model.Level);
        await Expect(versions.RowButtons).ToHaveCountAsync(0);
    }

    // KV-SEC-06: Bulk Change protection keeps the keys it could not change selected.
    // In a disposable project (Public and Standard), bulk Change protection of a public key and a Standard secret to
    // Standard offers only Standard; the public key fails and stays selected, the secret is unchanged (done, without a
    // new version), and both keep their level and version 1. The two pairs and the level come from the JSON model
    // (KeyValueSecretTests.json).
    [Test]
    [MethodDataSource(nameof(BulkLevelMoves))]
    [TestCase(90)]
    [UserRole(Role.Owner)]
    [DesktopOnly]
    [DisposableProject]
    public async Task KeyValues_BulkChangeProtection_KeepsFailedSelected(KeyValuePublicAndSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("p", PlatformData.KeyValueKey());
        Placeholders.Set("s", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v", PlatformData.Slug("value"));
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Public.Key, model.Public.Value);
        await new KeyValueDetail(App, project, model.Public.Key).CloseAsync();
        await keyValues.CreateSecretAsync(model.Secret.Key, model.Secret.Value, model.Level);
        await new KeyValueDetail(App, project, model.Secret.Key).CloseAsync();

        await Step(1, "Check the public key and the secret");
        await keyValues.SelectKey(model.Public.Key).CheckAsync();
        await keyValues.SelectKey(model.Secret.Key).CheckAsync();
        await Expect(keyValues.BulkSelected(2)).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Delete")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Change protection")).ToBeVisibleAsync();
        await Expect(keyValues.BulkActionButton("Clear selection")).ToBeVisibleAsync();

        await Step(2, "Click \"Change protection\"");
        await keyValues.BulkActionButton("Change protection").ClickAsync();
        var levels = keyValues.OpenMenuItems;
        await Expect(levels).ToHaveTextAsync([model.Level]);

        await Step(3, "Click \"Standard\"");
        await levels.First.ClickAsync();
        var move = new ConfirmDialog(App, $"Move 2 key(s) to {model.Level}?");
        await move.ExpectOpenAsync();
        await Expect(move.Description).ToHaveTextAsync("Each value is encrypted again under the new level as a new version; older versions keep their level until they expire. Public and HYOK keys are skipped.");

        await Step(4, "Click \"Change protection\" in the dialog");
        await move.ConfirmAsync("Change protection");
        await Expect(App.Toast(NotDoneTitle)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(NotDoneTitle)).ToHaveTextAsync(new Regex($"^{Regex.Escape(model.Public.Key)}: "));
        await Expect(keyValues.BulkSelected(1)).ToBeVisibleAsync();
        await Expect(keyValues.SelectKey(model.Public.Key)).ToBeCheckedAsync();
        await Expect(keyValues.SelectKey(model.Secret.Key)).Not.ToBeCheckedAsync();

        await Step(5, "Click \"Clear selection\"");
        await keyValues.BulkActionButton("Clear selection").ClickAsync();
        await Expect(keyValues.BulkActions).ToBeHiddenAsync();

        await Step(6, "Look at the rows of both keys");
        await Expect(keyValues.ItemCell(model.Public.Key, "Level")).ToHaveTextAsync("Public");
        await Expect(keyValues.ItemCell(model.Public.Key, "Version")).ToHaveTextAsync("v1");
        await Expect(keyValues.ItemCell(model.Secret.Key, "Level")).ToHaveTextAsync(model.Level);
        await Expect(keyValues.ItemCell(model.Secret.Key, "Version")).ToHaveTextAsync("v1");
    }
}
