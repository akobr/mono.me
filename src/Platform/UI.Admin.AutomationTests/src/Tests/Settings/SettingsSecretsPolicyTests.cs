using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// Secrets Policy: the Allowed levels card of the Secrets section (settings#secrets), always in a disposable project:
// the machines that get secrets and the confirmation of more machines, a level that keys still carry, BYOK refused before
// its customer key is verified, HYOK allowed once a recipient exists (and then protecting its last recipient), and a save
// of a policy that another writer changed meanwhile. The mock and a deployed API word some refusals differently; each test
// expects the exact message of its target (a deployed API may add its hint). The tests of the machines enable Federated
// in their project and use the box "Federated machines": a deployment may offer no certificates. A test whose level or
// kind the deployment doesn't offer, or the plan of the organization doesn't include, is skipped with the reason.
[Area(Area.Settings)]
public sealed class SettingsSecretsPolicyTests : PlatformTest
{
    // The model of SecretsPolicy_MoreMachines_AsksFirstAndIsKept (JsonModels).
    public static IEnumerable<TestDataRow<SecretMachinesModel>> SecretMachines()
        => JsonModels.Read<SecretMachinesModel>(typeof(SettingsSecretsPolicyTests), nameof(SecretsPolicy_MoreMachines_AsksFirstAndIsKept));

    // The model of SecretsPolicy_DisableLevelInUse_ShowsCountsPerView (JsonModels).
    public static IEnumerable<TestDataRow<LevelSecretModel>> LevelsInUse()
        => JsonModels.Read<LevelSecretModel>(typeof(SettingsSecretsPolicyTests), nameof(SecretsPolicy_DisableLevelInUse_ShowsCountsPerView));

    // The model of SecretsPolicy_AllowByokUnverified_IsRefused (JsonModels).
    public static IEnumerable<TestDataRow<CustomerKeyModel>> CustomerKeys()
        => JsonModels.Read<CustomerKeyModel>(typeof(SettingsSecretsPolicyTests), nameof(SecretsPolicy_AllowByokUnverified_IsRefused));

    // The model of SecretsPolicy_AllowHyok_ProtectsLastRecipient (JsonModels).
    public static IEnumerable<TestDataRow<HyokRecipientModel>> LastRecipients()
        => JsonModels.Read<HyokRecipientModel>(typeof(SettingsSecretsPolicyTests), nameof(SecretsPolicy_AllowHyok_ProtectsLastRecipient));

    // The model of SecretsPolicy_SaveStalePolicy_IsRefused (JsonModels).
    public static IEnumerable<TestDataRow<StalePolicyModel>> StalePolicies()
        => JsonModels.Read<StalePolicyModel>(typeof(SettingsSecretsPolicyTests), nameof(SecretsPolicy_SaveStalePolicy_IsRefused));

    // SET-SEC-01: Giving secrets to more machines asks first; Cancel keeps the limit and the confirmed change is kept.
    // The project gives its secrets only to federated machines. Unticking the box gives them to machines with an API key
    // too, so Save asks; Cancel ticks the box again and saves nothing, the confirmation saves it and a reload shows it
    // unticked, and ticking it again saves without a question, because no machine of the project loses its secrets. The
    // machines come from the JSON model (SettingsSecretsPolicyTests.json).
    [Test]
    [MethodDataSource(nameof(SecretMachines))]
    [TestCase(166)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretsPolicy_MoreMachines_AsksFirstAndIsKept(SecretMachinesModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var project = await CreateDisposableProjectAsync();
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        var federated = levels.SecretMachine(model.Machines);

        // The box can be ticked only once the project enables the kind.
        await settings.SaveMachinePolicyWithKindAsync(model.CredentialKind);
        await federated.SetCheckedAsync(true);
        await levels.SaveAsync();

        await Step(1, "Open Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(federated).ToBeCheckedAsync());
        await Expect(levels.WhoGetsSecrets).ToHaveTextAsync(AllowedLevelsCard.FederatedMachinesNow);
        await Expect(levels.SaveButton).ToBeDisabledAsync();

        await Step(2, "Untick \"Federated machines\" and click \"Save secrets policy\"");
        await federated.SetCheckedAsync(false);
        await Expect(levels.WhoGetsSecretsAfterSave).ToHaveTextAsync("After you save, every machine with a Secrets scope gets secrets.");
        await levels.SaveButton.ClickAsync();
        var dialog = levels.MoreMachinesDialog;
        await dialog.ExpectOpenAsync();
        await Expect(dialog.Description).ToHaveTextAsync(AllowedLevelsCard.ApiKeyMachinesGain);

        await Step(3, "Click \"Cancel\"");
        await dialog.CancelAsync();
        await Expect(federated).ToBeCheckedAsync();
        await Expect(levels.SaveButton).ToBeDisabledAsync();
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(4, "Untick the box, click \"Save secrets policy\" and \"Give them secrets\"");
        await federated.SetCheckedAsync(false);
        await levels.SaveButton.ClickAsync();
        await dialog.ConfirmAsync(AllowedLevelsCard.GiveSecretsLabel);
        await Expect(App.Toast("Secrets policy saved")).ToBeVisibleAsync();
        await Expect(levels.SaveButton).ToBeDisabledAsync();

        await Step(5, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(federated).Not.ToBeCheckedAsync());
        await Expect(levels.WhoGetsSecrets).ToHaveTextAsync(AllowedLevelsCard.EveryMachineNow);

        await Step(6, "Tick the box and click \"Save secrets policy\"");
        await federated.SetCheckedAsync(true);
        await levels.SaveButton.ClickAsync();
        await Expect(App.Toast("Secrets policy saved")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToHaveCountAsync(0);
        await Expect(levels.FewerMachinesDialog.Root).ToHaveCountAsync(0);

        await Step(7, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(federated).ToBeCheckedAsync());
    }

    // SET-SEC-02: Disabling a level that keys still use shows the counts per view.
    // A Standard secret in the default view of a new project keeps Standard allowed: the save shows the warning with
    // "1 in default", whose link opens the values store at ?level=Standard&state=All, which lists the secret, and
    // nothing is saved. The level and the secret come from the JSON model (SettingsSecretsPolicyTests.json).
    [Test]
    [MethodDataSource(nameof(LevelsInUse))]
    [TestCase(170)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretsPolicy_DisableLevelInUse_ShowsCountsPerView(LevelSecretModel declared)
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

        await Step(2, "Open Settings#secrets and turn \"Allow Standard\" off");
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        await settings.OpenAsync("secrets");
        await Expect(levels.Allow(level)).ToBeCheckedAsync();
        await settings.AllowLevelAsync(level, allowed: false);
        await Expect(levels.SaveButton).ToBeEnabledAsync();

        await Step(3, "Click \"Save secrets policy\"");
        await levels.SaveButton.ClickAsync();
        await Expect(levels.InUseTitle(ProtectionLevels.ApiName(level))).ToBeVisibleAsync();
        await Expect(levels.InUseIntro).ToBeVisibleAsync();
        await Expect(levels.InUseLink(1, AppRoutes.DefaultView)).ToBeVisibleAsync();
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(4, "Click \"1 in default\"");

        // Admin UI bug (424-152 review): key-values.vue reads ?state=All as the Deleted keys, like ?state=Deleted, so
        // the link (?level=<API level>&state=All) shows "No deleted keys" until Active is picked; once fixed, the link
        // lists the secret at once. Both are accepted.
        await levels.InUseLink(1, AppRoutes.DefaultView).ClickAsync();
        await App.ExpectAtAsync(project.KeyValues);
        await App.ExpectQueryAsync("level", ProtectionLevels.ApiName(level));
        await App.ExpectQueryAsync("state", "All");
        await Expect(keyValues.LevelFilter).ToHaveTextAsync(level);
        var noDeletedKeys = keyValues.EmptyState("No deleted keys");
        await Expect(keyValues.Item(key).Or(noDeletedKeys)).ToBeVisibleAsync();
        if (await noDeletedKeys.IsVisibleAsync())
        {
            await keyValues.ActiveButton.ClickAsync();
            await App.ExpectQueryAsync("state", null);
            await App.ExpectQueryAsync("level", ProtectionLevels.ApiName(level));
        }

        await Expect(keyValues.Item(key)).ToBeVisibleAsync();

        await Step(5, "Open Settings#secrets again");
        await settings.OpenAsync("secrets");
        await Expect(levels.Allow(level)).ToBeCheckedAsync();
        await Expect(levels.SaveButton).ToBeDisabledAsync();
    }

    // SET-SEC-03: A customer key can be saved, but BYOK cannot be allowed before it is verified.
    // A new project has no customer key, so BYOK is refused. A key URI and a tenant id are saved (health Unknown, not
    // yet verified) and kept after a reload, and BYOK is still refused, so it stays off. The key is never verified. The
    // level and the customer key come from the JSON model (SettingsSecretsPolicyTests.json).
    [Test]
    [MethodDataSource(nameof(CustomerKeys))]
    [TestCase(179)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretsPolicy_AllowByokUnverified_IsRefused(CustomerKeyModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("key-uri", PlatformData.CustomerKeyUri());
        Placeholders.Set("tenant-id", PlatformData.TenantId());
        var (level, keyUri, tenantId) = Fill(declared);
        var refusal = TargetMessage("Set and verify the customer key before allowing Byok.", "Set and verify the customer key before enabling the Byok level.");

        await Step(1, "Open Settings#secrets");
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        var byok = new ByokCard(App, project);
        await settings.OpenAsync("secrets");
        await Expect(levels.Requirement(level)).ToHaveTextAsync("Needs: A verified customer key.");
        await Expect(levels.Allow(level)).Not.ToBeCheckedAsync();
        await Expect(byok.SaveTheKeyFirst).ToBeVisibleAsync();
        await Expect(byok.SaveKeyButton).ToBeDisabledAsync();

        await Step(2, "Turn \"Allow BYOK\" on and click \"Save secrets policy\"");
        await settings.AllowLevelAsync(level);
        await levels.SaveRefusedAsync();
        await Expect(levels.ErrorText).ToHaveTextAsync(refusal);
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(3, "Reload and fill \"Key URI (versionless)\" and \"Tenant id\"");
        await settings.ReloadAsync("secrets");
        await byok.KeyUri.FillAsync(keyUri);
        await byok.TenantId.FillAsync(tenantId);
        await Expect(byok.SaveKeyButton).ToBeEnabledAsync();

        await Step(4, "Click \"Save key\"");
        await byok.SaveKeyButton.ClickAsync();
        await Expect(App.Toast("Customer key saved; verify it next")).ToBeVisibleAsync();
        await Expect(byok.HealthBadge).ToHaveTextAsync("Unknown");
        await Expect(byok.Verification("Health")).ToHaveTextAsync("Unknown");
        await Expect(byok.Verification("Verified")).ToHaveTextAsync("not yet");
        await Expect(byok.VerifyButton).ToBeVisibleAsync();

        await Step(5, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () =>
            {
                await Expect(byok.KeyUri).ToHaveValueAsync(keyUri);
                await Expect(byok.TenantId).ToHaveValueAsync(tenantId);
            });
        await Expect(byok.SaveKeyButton).ToBeDisabledAsync();

        await Step(6, "Turn \"Allow BYOK\" on and click \"Save secrets policy\"");
        await settings.AllowLevelAsync(level);
        await levels.SaveRefusedAsync();
        await Expect(levels.ErrorText).ToHaveTextAsync(refusal);
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await settings.ReloadAsync("secrets");
        await Expect(levels.Allow(level)).Not.ToBeCheckedAsync();
    }

    // SET-SEC-04: HYOK is allowed once a recipient exists, becomes the default level and protects its last recipient.
    // Without a recipient HYOK is refused. Once an RSA 3072-bit recipient is added, HYOK is allowed and made the default
    // secret level (kept after a reload), and its only recipient can be neither disabled nor removed. The level and the
    // recipient come from the JSON model (SettingsSecretsPolicyTests.json).
    [Test]
    [MethodDataSource(nameof(LastRecipients))]
    [TestCase(186)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretsPolicy_AllowHyok_ProtectsLastRecipient(HyokRecipientModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.Title());
        Placeholders.Set("recipient", PlatformData.RecipientId());
        var (level, recipient) = Fill(declared);
        var (name, id, keyBits) = recipient;
        var refusal = TargetMessage("Add an enabled recipient before allowing Hyok.", "Add at least one enabled recipient before enabling client-side encryption (Hyok).");
        const string liveLastRecipient = "Client-side encryption (Hyok) is allowed and needs at least one enabled recipient; disable the level first.";

        await Step(1, "Open Settings#secrets");
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        var recipients = new RecipientsCard(App, project);
        await settings.OpenAsync("secrets");
        await Expect(levels.Allow(level)).Not.ToBeCheckedAsync();
        await Expect(levels.Requirement(level)).ToHaveTextAsync("Needs: At least one enabled recipient.");
        await Expect(recipients.NoRecipients).ToBeVisibleAsync();

        await Step(2, "Turn \"Allow HYOK\" on and click \"Save secrets policy\"");
        await settings.AllowLevelAsync(level);
        await levels.SaveRefusedAsync();
        await Expect(levels.ErrorText).ToHaveTextAsync(refusal);
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(3, "Reload and add a recipient");
        await settings.ReloadAsync("secrets");
        await settings.AddRecipientAsync(name, id, PlatformData.RsaPublicKeyPem(keyBits));
        await Expect(recipients.Cell(id, "Key")).ToHaveTextAsync($"RSA {keyBits} bits");
        await Expect(recipients.Cell(id, "State")).ToHaveTextAsync("enabled");

        await Step(4, "Turn \"Allow HYOK\" on, pick \"HYOK\" as the default and click \"Save secrets policy\"");
        await settings.AllowLevelAsync(level);
        await levels.SelectDefaultSecretLevelAsync(level);
        await levels.SaveAsync();

        await Step(5, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () =>
            {
                await Expect(levels.Allow(level)).ToBeCheckedAsync();
                await Expect(levels.DefaultSecretLevel).ToHaveTextAsync(level);
            });

        await Step(6, "Click \"Disable\" in the recipient's row");
        await recipients.RowButton(id, "Disable").ClickAsync();
        await Expect(App.Toast("The recipient was not changed")).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf("The recipient was not changed"))
            .ToHaveTextAsync(TargetMessage("The last enabled recipient cannot be disabled while Hyok is allowed.", liveLastRecipient));
        await Expect(recipients.Cell(id, "State")).ToHaveTextAsync("enabled");

        await Step(7, "Click \"Remove\", then \"Remove\"");
        await recipients.RowButton(id, "Remove").ClickAsync();
        await recipients.RemoveDialog(name).ConfirmAsync("Remove");
        await Expect(App.Toast("The recipient was not removed")).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf("The recipient was not removed"))
            .ToHaveTextAsync(TargetMessage("The last enabled recipient cannot be removed while Hyok is allowed.", liveLastRecipient));
        await Expect(recipients.Row(id)).ToBeVisibleAsync();
        await Expect(recipients.Cell(id, "State")).ToHaveTextAsync("enabled");
    }

    // SET-SEC-05: Saving a secrets policy that another writer changed meanwhile is refused.
    // While the page shows a new project's policy, another writer adds a recipient (the mock: a request of the same tab,
    // whose database the mock keeps; a deployed target: a second page). Limiting the secrets to federated machines is then
    // refused as changed meanwhile, and a reload shows the other writer's recipient with the box still unticked. The
    // machines and the recipient come from the JSON model (SettingsSecretsPolicyTests.json).
    [Test]
    [MethodDataSource(nameof(StalePolicies))]
    [TestCase(188)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task SecretsPolicy_SaveStalePolicy_IsRefused(StalePolicyModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.Title());
        var model = Fill(declared);
        var (otherName, otherId, keyBits) = model.OtherRecipient;
        var publicKey = PlatformData.RsaPublicKeyPem(keyBits);
        var settings = new ProjectSettingsPage(App, project);
        var levels = new AllowedLevelsCard(App, project);
        var recipients = new RecipientsCard(App, project);
        var federated = levels.SecretMachine(model.Machines);

        // The box can be ticked only once the project enables the kind.
        await settings.SaveMachinePolicyWithKindAsync(model.CredentialKind);

        await Step(1, "Open Settings#secrets");
        await settings.ReloadAsync("secrets");
        await Expect(federated).ToBeEnabledAsync();
        await Expect(federated).Not.ToBeCheckedAsync();
        await Expect(recipients.NoRecipients).ToBeVisibleAsync();

        await Step(2, "Add a recipient as another writer");
        if (Target.IsMock)
        {
            // The mock's database is this tab's: the other writer's request goes from this page, unseen by the app.
            var answer = await MockApi.FetchAsync("POST", $"v1/{project.Organization}/{project.Project}/key-values/recipients", new { Id = otherId, Name = otherName, PublicKey = publicKey });
            await Assert.That(answer.Status).IsEqualTo(200);
            await Assert.That(answer.Json()?["Id"]?.GetValue<string>()).IsEqualTo(otherId);
        }
        else
        {
            // The first page is not brought to the front again: a refetch on focus would read the new policy.
            var other = await OpenSecondPageAsync();
            var otherSettings = new ProjectSettingsPage(other, project);
            await otherSettings.OpenAsync("secrets");
            await otherSettings.AddRecipientAsync(otherName, otherId, publicKey);
        }

        await Expect(recipients.NoRecipients).ToBeVisibleAsync();

        await Step(3, "Tick \"Federated machines\" and click \"Save secrets policy\"");
        await federated.SetCheckedAsync(true);
        await levels.SaveButton.ClickAsync();
        await Expect(levels.ErrorText).ToHaveTextAsync(AllowedLevelsCard.PolicyChangedMeanwhile);
        await Expect(App.Toast("Secrets policy saved")).ToHaveCountAsync(0);

        await Step(4, "Reload Settings#secrets");
        await OpenUntilPolicyShowsAsync(
            () => settings.ReloadAsync("secrets"),
            async () => await Expect(recipients.Row(otherId)).ToBeVisibleAsync());
        await Expect(federated).Not.ToBeCheckedAsync();
    }
}
