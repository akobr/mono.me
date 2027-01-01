using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// /<organization>/<project>/settings, a stack of cards (h2): "Project", "Annotations", "Dates", "Annotation types",
// "Machine authentication", "Certificate authority", then the section "Secrets" (settings#secrets, focused once the
// cards above loaded) with its cards (h3) "Allowed levels", "Key-encryption keys", "Bring your own key" and
// "Recipients (HYOK)". The navbar's title is hidden below 2xl, so the "Project" heading is the sign the page is there.
// - Project: the access point and, for an Administrator or Owner, the description with "Save description" (disabled
//   until it changes; the toast "Description saved"); a Reader sees the text only.
// - Annotations ("Default time zone"), Dates ("Date format") and Annotation types: the project settings, which the API
//   keeps for everyone in the project. An Administrator or Owner changes them in one draft, with "Use the default" of
//   the zone and the format and "Reset to built-in" of the types, and saves it with "Save project settings" below
//   Annotation types (the toast "Project settings saved"); below Administrator the fields are disabled and each card
//   shows the badge "Administrator" and "Only Administrators change the project settings.". A banner above them offers
//   to save the settings this browser kept before the API stored them.
// - Machine authentication (Administrator and up): the checkboxes of "Enabled credential kinds" (ApiKey, Certificate,
//   CertificateAndApiKey, ClientCredentials, Federated), "Default for new machines", "Save machine policy" (the toast
//   "Machine policy saved"). A new project enables ApiKey only. Turning off the last kind of the machines that the
//   Secrets section limits the secrets to asks first (SecretDeliveryDialog). A kind that the deployment doesn't offer, or
//   that the plan of the organization doesn't include, has a disabled checkbox with the reason under it (424-458); a test
//   that enables it is skipped with the reason (FeatureLimits). A deployment can leave out what it doesn't offer and the
//   project doesn't use (424-607): the kind, the level and the box of Allowed levels, and the cards and rows that only
//   belong to them (ShowsCertificateMachinesAsync, ShowsLevelAsync); such a test is skipped too.
// - Certificate authority: "Download CA certificate (PEM)" (storyteller-ca.pem), for every role.
// - Secrets (Administrator and up change them): a switch "Allow <level>" per level (Public always on), "Default secret
//   level", "Only these machines get secrets" (AllowedLevelsCard), "Save secrets policy" (the toast "Secrets policy
//   saved"; a refused change is an alert in the card, no toast), and "Add recipient" (Name, Id (optional), Public key: an
//   RSA key of 3072 bits or more as PEM or JWK; the toast "Recipient <id> added"). HYOK needs an enabled recipient, BYOK
//   a verified customer key.
// The project settings, machine policy, secrets policy and recipients are project-wide: change them only in a
// disposable project.
public sealed partial class ProjectSettingsPage(App app, AppRoutes routes)
{
    // Every credential kind, by its API name, which is also the name of its checkbox.
    private static readonly string[] CredentialKinds = ["ApiKey", "Certificate", "CertificateAndApiKey", "ClientCredentials", "Federated"];

    public ILocator ProjectHeading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "Project", Exact = true, Level = 2 });

    public ILocator Description => app.Page.GetByRole(AriaRole.Textbox, new() { Name = "Description", Exact = true });

    public ILocator SaveDescriptionButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Save description", Exact = true });

    // The time zone new annotations of the project start in (a project setting, for everyone; "UTC" by default).
    public TimeZoneSelect DefaultTimeZone => new(app, app.Page.GetByRole(AriaRole.Button, new() { Name = "Default time zone", Exact = true }));

    public ILocator MachineAuthenticationCard => Card("Machine authentication", 2);

    public ILocator DefaultCredentialKind => MachineAuthenticationCard.GetByRole(AriaRole.Combobox, new() { Name = "Default for new machines", Exact = true });

    public ILocator SaveMachinePolicyButton => MachineAuthenticationCard.GetByRole(AriaRole.Button, new() { Name = "Save machine policy", Exact = true });

    // The question of "Save machine policy" when it turns off the last kind of the machines that get secrets.
    public SecretDeliveryDialog SecretDeliveryDialog => new(app);

    public ILocator DownloadCaButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Download CA certificate (PEM)", Exact = true });

    // section#secrets, the target of settings#secrets.
    public ILocator SecretsSection => app.Page.Locator("section#secrets");

    public ILocator AllowedLevelsCard => Card("Allowed levels", 3);

    public ILocator DefaultSecretLevel => AllowedLevelsCard.GetByRole(AriaRole.Combobox, new() { Name = "Default secret level", Exact = true });

    public ILocator SaveSecretsPolicyButton => AllowedLevelsCard.GetByRole(AriaRole.Button, new() { Name = "Save secrets policy", Exact = true });

    // The error alert of a refused save of Allowed levels, by its role, which a screen reader announces: its text is the
    // API's message. The warning of a level in use has no role.
    public ILocator SecretsPolicyRefusal => AllowedLevelsCard.GetByRole(AriaRole.Alert);

    public ILocator RecipientsCard => Card("Recipients (HYOK)", 3);

    public ILocator AddRecipientButton => RecipientsCard.GetByRole(AriaRole.Button, new() { Name = "Add recipient", Exact = true });

    // The fields of the open add form of a recipient; required fields' names end in '*'.
    public ILocator RecipientName => RecipientsCard.GetByRole(AriaRole.Textbox, new() { NameRegex = RecipientNameLabel() });

    public ILocator RecipientId => RecipientsCard.GetByRole(AriaRole.Textbox, new() { Name = "Id (optional)", Exact = true });

    public ILocator RecipientPublicKey => RecipientsCard.GetByRole(AriaRole.Textbox, new() { NameRegex = PublicKeyLabel() });

    public ILocator AddButton => RecipientsCard.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true });

    // The checkboxes of "Enabled credential kinds" and the switches "Allow <level>" that the page shows.
    private ILocator KindBoxes => MachineAuthenticationCard.GetByRole(AriaRole.Checkbox);

    private ILocator KnownKindBoxes => CredentialKinds.Select(CredentialKind).Aggregate((all, box) => all.Or(box));

    private ILocator LevelSwitches => AllowedLevelsCard.GetByRole(AriaRole.Switch);

    private ILocator KnownLevelSwitches => ProtectionLevels.Labels.Select(AllowLevel).Aggregate((all, level) => all.Or(level));

    // A checkbox of "Enabled credential kinds", by the kind's API name: ApiKey, Certificate, CertificateAndApiKey,
    // ClientCredentials or Federated.
    public ILocator CredentialKind(string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        return MachineAuthenticationCard.GetByRole(AriaRole.Checkbox, new() { Name = kind, Exact = true });
    }

    // The switch "Allow <level>" of Allowed levels, by the level's label (Public, Standard, HSM, BYOK, HYOK) or its API
    // name (Hsm, Byok, Hyok).
    public ILocator AllowLevel(string level)
    {
        return AllowedLevelsCard.GetByRole(AriaRole.Switch, new() { Name = $"Allow {ProtectionLevels.Label(level)}", Exact = true });
    }

    // Whether "Enabled credential kinds" leaves the kind out, for an Administrator: the deployment doesn't offer it, and the
    // project doesn't enable it.
    public Task<bool> LeavesOutCredentialKindAsync(string kind)
    {
        return FeatureLimits.IsLeftOutAsync(CredentialKind(kind), KindBoxes, KnownKindBoxes, SaveMachinePolicyButton);
    }

    // Whether the settings show what belongs to machines with a certificate: a kind of them for an Administrator, and below
    // it, who can't see the kinds, their box of "Only these machines get secrets". A deployment can leave out what it
    // doesn't offer (424-607), and the card "Certificate authority" goes with these kinds.
    public async Task<bool> ShowsCertificateMachinesAsync()
    {
        await Expect(AllowLevel("Public")).ToBeVisibleAsync();
        await Expect(SaveMachinePolicyButton.Or(MachinePolicyAdministratorsOnly)).ToBeVisibleAsync();
        var shown = await SaveMachinePolicyButton.IsVisibleAsync()
            ? CredentialKind("Certificate").Or(CredentialKind("CertificateAndApiKey"))
            : new AllowedLevelsCard(app, routes).SecretMachine(Pages.AllowedLevelsCard.CertificateMachines);
        return await shown.CountAsync() > 0;
    }

    // Whether Allowed levels shows the level: a deployment can leave out one that it doesn't offer (424-607). Its card
    // ("Bring your own key", "Recipients (HYOK)") or its row of "Key-encryption keys" (HSM) is then gone too, unless the
    // project still has a customer key, a recipient or an HSM key.
    public async Task<bool> ShowsLevelAsync(string level)
    {
        return !await FeatureLimits.IsLeftOutAsync(AllowLevel(level), LevelSwitches, KnownLevelSwitches, AllowLevel("Public"));
    }

    // The row of a recipient in the Recipients table, by its exact id.
    public ILocator Recipient(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return RecipientsCard.GetByRole(AriaRole.Row).Filter(new() { Has = app.Page.GetByRole(AriaRole.Cell, new() { Name = id, Exact = true }) });
    }

    // Opens the settings, at a section when given (e.g. "secrets" for settings#secrets), and waits for the "Project"
    // card and the section.
    public async Task OpenAsync(string? section = null)
    {
        await app.GotoAsync(routes.Settings(section));
        await app.WaitForReadyAsync();
        await Expect(ProjectHeading).ToBeVisibleAsync();
        if (section is not null)
        {
            await Expect(app.Page.Locator($"#{section}")).ToBeVisibleAsync();
        }
    }

    public async Task SaveDescriptionAsync(string description)
    {
        ArgumentNullException.ThrowIfNull(description);

        await Description.FillAsync(description);
        await SaveDescriptionButton.ClickAsync();
        await Expect(app.Toast("Description saved")).ToBeVisibleAsync();
    }

    // Checks the kind (its API name) in "Enabled credential kinds", once the policy loaded; save it with
    // SaveMachinePolicyAsync. Skips the test when the deployment or the plan keeps the kind from the project.
    public async Task EnableCredentialKindAsync(string kind)
    {
        var (control, what) = (CredentialKind(kind), $"the credential kind {kind}");
        await FeatureLimits.SkipWhenLeftOutAsync(control, KindBoxes, KnownKindBoxes, SaveMachinePolicyButton, what);
        await FeatureLimits.TurnOnAsync(control, what);
    }

    // Saves the machine policy and waits for the toast "Machine policy saved". A save that asks about the secrets first
    // (SecretDeliveryDialog) shows the toast only after the answer, so it does not go through this method. A refused
    // save, whose toast has the API's message, skips the test when the deployment or the plan keeps a kind from the
    // project, and fails it otherwise.
    public async Task SaveMachinePolicyAsync()
    {
        await SaveMachinePolicyButton.ClickAsync();
        await FeatureLimits.ExpectDoneAsync(
            app.Toast("Machine policy saved"),
            app.ToastDescriptionOf("The policy was not saved"),
            $"The machine policy of {routes.Organization}/{routes.Project}");
    }

    // Clicks "Download CA certificate (PEM)": the action of PlatformTest.DownloadAsync, which returns storyteller-ca.pem.
    public async Task DownloadCaAsync()
    {
        await DownloadCaButton.ClickAsync();
    }

    // Turns the switch of the level on (or off) in Allowed levels, once the policy loaded; save it with
    // SaveSecretsPolicyAsync. Turning it on skips the test when the deployment or the plan keeps the level from the
    // project.
    public async Task AllowLevelAsync(string level, bool allowed = true)
    {
        if (allowed)
        {
            await SkipWithoutLevelAsync(level);
            await FeatureLimits.TurnOnAsync(AllowLevel(level), WhatLevel(level));
        }
        else
        {
            await AllowLevel(level).SetCheckedAsync(false);
        }
    }

    // Skips the test when Allowed levels leaves the level out, because the deployment doesn't offer it: for a test that
    // looks at the level before it allows it.
    public async Task SkipWithoutLevelAsync(string level)
    {
        await FeatureLimits.SkipWhenLeftOutAsync(AllowLevel(level), LevelSwitches, KnownLevelSwitches, AllowLevel("Public"), WhatLevel(level));
    }

    // Saves Allowed levels, the default level and the machines that get secrets, and waits for the toast "Secrets policy
    // saved". A change of the machines may ask first (AllowedLevelsCard). A refused change shows an alert in the card
    // instead of the toast: it skips the test when the deployment or the plan keeps the level from the project, and
    // fails it otherwise.
    public async Task SaveSecretsPolicyAsync()
    {
        await SaveSecretsPolicyButton.ClickAsync();
        await FeatureLimits.ExpectDoneAsync(
            app.Toast("Secrets policy saved"),
            SecretsPolicyRefusal,
            $"The secrets policy of {routes.Organization}/{routes.Project}");
    }

    // Adds a HYOK recipient: "Add recipient", Name, Id (optional; null lets the API generate one) and Public key (PEM or
    // JWK), then "Add". Returns once the toast "Recipient <id> added" showed and the form closed. Skips the test when the
    // deployment leaves out HYOK, and its card with it.
    public async Task AddRecipientAsync(string name, string? id, string publicKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKey);

        await SkipWithoutLevelAsync("HYOK");
        await AddRecipientButton.ClickAsync();
        await RecipientName.FillAsync(name);
        if (id is not null)
        {
            await RecipientId.FillAsync(id);
        }

        await RecipientPublicKey.FillAsync(publicKey);
        await AddButton.ClickAsync();
        await Expect(id is null ? app.Toast(RecipientAdded()) : app.Toast($"Recipient {id} added")).ToBeVisibleAsync();
        await Expect(AddButton).ToBeHiddenAsync();
    }

    private static string WhatLevel(string level)
    {
        return $"the secret level {ProtectionLevels.Label(level)}";
    }

    // A card of the page by its heading (level 2, or 3 inside Secrets).
    private ILocator Card(string heading, int level)
    {
        return NuxtLocators.Card(app.Page.Locator(":root"), heading, level);
    }

    [GeneratedRegex(@"^Name\*?$")]
    private static partial Regex RecipientNameLabel();

    [GeneratedRegex(@"^Public key\*?$")]
    private static partial Regex PublicKeyLabel();

    [GeneratedRegex("^Recipient .+ added$")]
    private static partial Regex RecipientAdded();
}
