using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// Keys and Recipients: the Key-encryption keys card (rotating the Standard key after a confirmation, allowing HSM,
// which creates the HSM key, and rotating that one) and the Recipients (HYOK) card (adding RSA keys of 3072 bits,
// refusing invalid ones, disabling, enabling and removing), in a disposable project. A deployed API re-wraps after a
// rotation in its hourly maintenance, so the tests do not wait for it; where the deployment doesn't offer HSM or the plan
// of the organization doesn't include it, the HSM test is skipped with the reason.
[Area(Area.Settings)]
public sealed partial class SettingsKeysRecipientsTests : PlatformTest
{
    // The model of SecretKeys_RotateStandardKey_ShowsNewVersion (JsonModels).
    public static IEnumerable<TestDataRow<LevelSecretModel>> RotatedLevels()
        => JsonModels.Read<LevelSecretModel>(typeof(SettingsKeysRecipientsTests), nameof(SecretKeys_RotateStandardKey_ShowsNewVersion));

    // The model of Recipients_AddDisableRemove_RefusesInvalidKeys (JsonModels).
    public static IEnumerable<TestDataRow<RecipientKeysModel>> RecipientKeys()
        => JsonModels.Read<RecipientKeysModel>(typeof(SettingsKeysRecipientsTests), nameof(Recipients_AddDisableRemove_RefusesInvalidKeys));

    // The model of SecretKeys_AllowHsm_CreatesAndRotatesHsmKey (JsonModels).
    public static IEnumerable<TestDataRow<AllowedLevelModel>> AllowedLevels()
        => JsonModels.Read<AllowedLevelModel>(typeof(SettingsKeysRecipientsTests), nameof(SecretKeys_AllowHsm_CreatesAndRotatesHsmKey));

    // SET-KEY-01: Administrator rotates the Standard key after confirming.
    // A new project with a Standard secret has a Standard key (a deployed one gets it with the first secret) and no
    // HSM key. "Rotate now" asks first; Cancel keeps the version, Rotate gives a new one, kept after a reload, and the
    // re-wrap alert targets it. The level and the secret come from the JSON model (SettingsKeysRecipientsTests.json).
    [Test]
    [MethodDataSource(nameof(RotatedLevels))]
    [TestCase(197)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretKeys_RotateStandardKey_ShowsNewVersion(LevelSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("key", PlatformData.KeyValueKey());
        Placeholders.Set("value", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var (level, key) = (model.Level, model.Secret.Key);

        await Step(1, "Create the secret in the Values store");
        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateSecretAsync(key, model.Secret.Value);
        await Expect(keyValues.LevelBadge(key)).ToHaveTextAsync(level);

        await Step(2, "Open Settings#secrets, card \"Key-encryption keys\"");
        var settings = new ProjectSettingsPage(App, project);
        var keys = new KeyEncryptionKeysCard(App);
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(keys.RotateButton(level)).ToBeVisibleAsync());
        await Expect(keys.KeyValue(level, "Key")).ToHaveTextAsync(NotBlank());
        await Expect(keys.CurrentVersion(level)).ToHaveTextAsync(NotBlank());
        await Expect(keys.KeyValue(level, "Next rotation")).ToHaveTextAsync(NotBlank());

        // A deployment may leave out the row with the level that it doesn't offer.
        var hsm = Target.IsMock || await settings.ShowsLevelAsync("HSM");
        await Expect(keys.RowText("HSM", KeyEncryptionKeysCard.NoHsmKey)).ToBeVisibleAsync(new() { Visible = hsm });

        await Step(3, "Note \"Current version\" and click \"Rotate now\"");
        var before = await keys.CurrentVersionAsync(level);

        var dialog = keys.RotateDialog(level);
        await keys.RotateButton(level).ClickAsync();
        await dialog.ExpectOpenAsync();
        await Expect(dialog.Description).ToHaveTextAsync(KeyEncryptionKeysCard.RotateDialogDescription);

        await Step(4, "Click \"Cancel\"");
        await dialog.CancelAsync();
        await Expect(keys.CurrentVersion(level)).ToHaveTextAsync(before);
        await App.ExpectNoToastAsync();

        await Step(5, "Click \"Rotate now\" and then \"Rotate\"");
        await keys.RotateButton(level).ClickAsync();
        await dialog.ConfirmAsync("Rotate");
        await Expect(App.Toast($"{level} key rotated")).ToBeVisibleAsync();
        await Expect(keys.CurrentVersion(level)).Not.ToHaveTextAsync(before);
        var rotated = await keys.CurrentVersionAsync(level);

        await Step(6, "Look under the keys");
        await Expect(keys.RewrapTitle).ToHaveTextAsync(Target.IsMock ? MockStandardRewrap() : StandardRewrap());
        await Expect(keys.RewrapDescription).ToHaveTextAsync(TargetKeyVersion(rotated));

        await Step(7, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(keys.CurrentVersion(level)).ToHaveTextAsync(rotated));
    }

    // SET-KEY-02: Administrator adds, disables, enables and removes a recipient, and invalid keys are refused.
    // The add form needs a name and a key: a text that is no key and an RSA key of 2048 bits are refused in the form,
    // which keeps the input. An RSA key of 3072 bits as PEM is added with its id; the recipient is disabled and enabled
    // again without a toast, kept when the removal is cancelled, and removed after the confirmation. The recipient, the
    // text that is no key and the sizes of the keys come from the JSON model (SettingsKeysRecipientsTests.json).
    [Test]
    [MethodDataSource(nameof(RecipientKeys))]
    [TestCase(211)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Recipients_AddDisableRemove_RefusesInvalidKeys(RecipientKeysModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.Title());
        Placeholders.Set("recipient", PlatformData.RecipientId());
        var model = Fill(declared);
        var (name, id, keyBits) = model.Recipient;

        await Step(1, "Open Settings#secrets, card \"Recipients (HYOK)\"");
        var settings = new ProjectSettingsPage(App, project);
        var recipients = new RecipientsCard(App, project);
        await settings.OpenAsync("secrets");
        await settings.SkipWithoutLevelAsync("HYOK");
        await Expect(recipients.NoRecipients).ToBeVisibleAsync();

        await Step(2, "Click \"Add recipient\" and fill only \"Name*\"");
        await recipients.OpenFormAsync();
        await recipients.Name.FillAsync(name);
        await Expect(recipients.Id).ToBeVisibleAsync();
        await Expect(recipients.PublicKey).ToBeVisibleAsync();
        await Expect(recipients.AddButton).ToBeDisabledAsync();

        await Step(3, "Fill \"Public key*\" with \"not a key\" and click \"Add\"");
        await recipients.PublicKey.FillAsync(model.InvalidKey);
        await recipients.AddButton.ClickAsync();
        await Expect(recipients.FormError).ToHaveTextAsync(TargetMessage(
            "The public key is neither PEM nor a JWK object.",
            "The public key is not valid: The public key is neither PEM nor a JWK object."));
        await Expect(recipients.Name).ToHaveValueAsync(name);
        await Expect(recipients.PublicKey).ToHaveValueAsync(model.InvalidKey);
        await Expect(recipients.Rows).ToHaveCountAsync(0);

        await Step(4, "Replace the key with a 2048-bit JWK and click \"Add\"");

        // A JWK, because the mock takes any PEM as 3072 bits.
        await recipients.PublicKey.FillAsync(PlatformData.RsaPublicJwk(model.ShortKeyBits));
        await recipients.AddButton.ClickAsync();
        await Expect(recipients.FormError).ToHaveTextAsync(TargetMessage(
            "The recipient key must have at least 3072 bits.",
            $"The public key has {model.ShortKeyBits} bits; at least 3072 are needed."));
        await Expect(recipients.Rows).ToHaveCountAsync(0);

        await Step(5, "Replace the key with a 3072-bit PEM, fill \"Id (optional)\" and click \"Add\"");
        await recipients.PublicKey.FillAsync(PlatformData.RsaPublicKeyPem(keyBits));
        await recipients.Id.FillAsync(id);
        await recipients.AddButton.ClickAsync();
        await Expect(App.Toast($"Recipient {id} added")).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf($"Recipient {id} added")).ToHaveTextAsync(RecipientsCard.AddedDescription);
        await Expect(recipients.Name).ToHaveCountAsync(0);
        await Expect(recipients.Rows).ToHaveCountAsync(1);
        await Expect(recipients.Cell(id, "Name")).ToHaveTextAsync(name);
        await Expect(recipients.Cell(id, "Id")).ToHaveTextAsync(id);
        await Expect(recipients.Cell(id, "Key")).ToHaveTextAsync($"RSA {keyBits} bits");
        await Expect(recipients.Cell(id, "State")).ToHaveTextAsync("enabled");

        await Step(6, "Click \"Disable\" in the row, then \"Enable\"");

        // The toast of the added recipient may still be open.
        await App.ExpectToastsGoneAsync();
        await recipients.SetEnabledAsync(id, enabled: false);
        await App.ExpectNoToastAsync();
        await recipients.SetEnabledAsync(id, enabled: true);
        await App.ExpectNoToastAsync();

        await Step(7, "Click \"Remove\", then \"Cancel\"");
        var dialog = recipients.RemoveDialog(name);
        await recipients.RowButton(id, "Remove").ClickAsync();
        await dialog.ExpectOpenAsync();
        await Expect(dialog.Description).ToHaveTextAsync(RecipientsCard.RemoveDialogDescription);
        await dialog.CancelAsync();
        await Expect(recipients.Row(id)).ToBeVisibleAsync();

        await Step(8, "Click \"Remove\", then \"Remove\"");
        await recipients.RowButton(id, "Remove").ClickAsync();
        await dialog.ConfirmAsync("Remove");
        await Expect(App.Toast($"Recipient {id} removed")).ToBeVisibleAsync();
        await Expect(recipients.NoRecipients).ToBeVisibleAsync();
        await Expect(recipients.Rows).ToHaveCountAsync(0);
    }

    // SET-KEY-03: Allowing HSM creates the HSM key, which an Administrator rotates.
    // A new project has no HSM key. Allowing HSM (skipped where the project can't have it) creates it, with its
    // backend, key, version and next rotation; its own "Rotate now" asks first and gives a new version, kept after a
    // reload with HSM still allowed, and the re-wrap alert targets it. The level comes from the JSON model
    // (SettingsKeysRecipientsTests.json).
    [Test]
    [MethodDataSource(nameof(AllowedLevels))]
    [TestCase(215)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretKeys_AllowHsm_CreatesAndRotatesHsmKey(AllowedLevelModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var level = model.Level;
        var project = await CreateDisposableProjectAsync();

        await Step(1, "Open Settings#secrets");
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        var keys = new KeyEncryptionKeysCard(App);
        await settings.OpenAsync("secrets");
        await levels.SkipWithoutLevelAsync(level);
        await Expect(levels.Allow(level)).Not.ToBeCheckedAsync();
        await Expect(levels.Requirement(level)).ToHaveTextAsync("Needs: An HSM provider is configured in the deployment.");
        await Expect(keys.RowText(level, KeyEncryptionKeysCard.NoHsmKey)).ToBeVisibleAsync();
        await Expect(keys.RotateButton(level)).ToHaveCountAsync(0);

        await Step(2, "Turn \"Allow HSM\" on and click \"Save secrets policy\"");
        await levels.AllowLevelOrSkipAsync(level);
        await Expect(levels.SaveButton).ToBeDisabledAsync();

        await Step(3, "Look at the HSM row of \"Key-encryption keys\"");

        // The mock creates a Key Vault Premium key named after the project, at version 0f1e2d3c.
        await Expect(keys.RowText(level, Target.IsMock ? MockHsmBackend() : HsmBackend())).ToBeVisibleAsync();
        await Expect(keys.KeyValue(level, "Key")).ToHaveTextAsync(Target.IsMock ? new Regex($"^hsm-{project.Organization}-{project.Project}$") : NotBlank());
        await Expect(keys.CurrentVersion(level)).ToHaveTextAsync(Target.IsMock ? MockHsmVersion() : NotBlank());
        await Expect(keys.KeyValue(level, "Next rotation")).ToHaveTextAsync(NotBlank());
        await Expect(keys.RotateButton(level)).ToBeVisibleAsync();

        await Step(4, "Note the HSM \"Current version\" and click its \"Rotate now\"");
        var before = await keys.CurrentVersionAsync(level);

        var dialog = keys.RotateDialog(level);
        await keys.RotateButton(level).ClickAsync();
        await dialog.ExpectOpenAsync();
        await Expect(dialog.Description).ToHaveTextAsync(KeyEncryptionKeysCard.RotateDialogDescription);

        await Step(5, "Click \"Rotate\"");
        await dialog.ConfirmAsync("Rotate");
        await Expect(App.Toast($"{level} key rotated")).ToBeVisibleAsync();
        await Expect(keys.CurrentVersion(level)).Not.ToHaveTextAsync(before);
        var rotated = await keys.CurrentVersionAsync(level);
        await Expect(keys.RewrapTitle).ToHaveTextAsync(Target.IsMock ? MockHsmRewrap() : HsmRewrap());
        await Expect(keys.RewrapDescription).ToHaveTextAsync(TargetKeyVersion(rotated));

        await Step(6, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () =>
            {
                await Expect(levels.Allow(level)).ToBeCheckedAsync();
                await Expect(keys.CurrentVersion(level)).ToHaveTextAsync(rotated);
            });
    }

    // The end of the re-wrap's description: "…; target key version <version>." (no error after it).
    private static Regex TargetKeyVersion(string version)
    {
        return new Regex($"; target key version {Regex.Escape(version)}\\.$");
    }

    [GeneratedRegex(@"\S")]
    private static partial Regex NotBlank();

    // The mock re-wraps at once; a deployed API in its hourly maintenance, so its alert usually shows the re-wrap in
    // progress.
    [GeneratedRegex("^Re-wrap of the Standard values complete$")]
    private static partial Regex MockStandardRewrap();

    [GeneratedRegex("^(Re-wrapping the Standard values|Re-wrap of the Standard values complete)$")]
    private static partial Regex StandardRewrap();

    [GeneratedRegex("^Re-wrap of the Hsm values complete$")]
    private static partial Regex MockHsmRewrap();

    [GeneratedRegex("^(Re-wrapping the Hsm values|Re-wrap of the Hsm values complete)$")]
    private static partial Regex HsmRewrap();

    [GeneratedRegex("^Key Vault Premium$")]
    private static partial Regex MockHsmBackend();

    [GeneratedRegex("^(Key Vault Premium|Managed HSM)$")]
    private static partial Regex HsmBackend();

    [GeneratedRegex("^0f1e2d3c$")]
    private static partial Regex MockHsmVersion();
}
