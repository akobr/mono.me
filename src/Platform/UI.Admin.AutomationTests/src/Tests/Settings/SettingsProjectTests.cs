using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// Project and Roles: the Project card of Settings and what each role sees there. An Administrator sees every section
// and changes the description (in a disposable project); a Reader sees everything read-only; a Contributor sees the
// project settings read-only too and none of the administrator actions.
[Area(Area.Settings)]
public sealed partial class SettingsProjectTests : PlatformTest
{
    // The cards of the project settings, which only Administrators and Owners change.
    private static readonly string[] ProjectSettingsCards = ["Annotations", "Dates", "Annotation types"];

    // The model of Settings_SaveDescription_ShowsOnOrganizationOverview (JsonModels).
    public static IEnumerable<TestDataRow<DescriptionLengthsModel>> DescriptionLengths()
        => JsonModels.Read<DescriptionLengthsModel>(typeof(SettingsProjectTests), nameof(Settings_SaveDescription_ShowsOnOrganizationOverview));

    // SET-PRJ-01: Settings page shows every section of the project for an Administrator.
    // Read-only: an Administrator or Owner of the target project sees the Project card with the access point, the role
    // and the number of members, every card and the four cards of the Secrets section, and the administrator controls:
    // the description form, the project settings without the badge "Administrator" and with "Save project settings"
    // (disabled while nothing changed), "Save machine policy", the CA download and the secrets policy with Public always
    // allowed.
    [Test]
    [Elementary]
    [TestCase(17)]
    [NoInputModel("It only opens the project's Settings as an Administrator and looks at its sections and controls.")]
    [UserRole(Role.Admin)]
    public async Task Settings_OpenAsAdministrator_ShowsEverySection()
    {
        var settings = new ProjectSettingsPage(App, Routes);
        await Step(1, "Open the project's Settings");
        await settings.OpenAsync();

        await Expect(settings.ProjectValue("Access point")).ToHaveTextAsync($"{Routes.Organization}.{Routes.Project}");
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync(AdministratorRole());
        await Expect(settings.ProjectValue("Members")).ToHaveTextAsync(MemberCount());

        await Step(2, "Look at the cards");
        foreach (var heading in new[] { "Annotations", "Dates", "Annotation types", "Machine authentication", "Secrets" })
        {
            await Expect(settings.CardHeading(heading)).ToBeVisibleAsync();
        }

        // A deployment may leave out the cards of what it doesn't offer (424-607); the mock shows them all.
        var certificates = Target.IsMock || await settings.ShowsCertificateMachinesAsync();
        await Expect(settings.CardHeading("Certificate authority")).ToBeVisibleAsync(new() { Visible = certificates });

        await Step(3, "Look at the administrator controls");
        await Expect(settings.Description).ToBeVisibleAsync();
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();

        await settings.WaitForEditableSettingsAsync();
        await Expect(settings.SaveSettingsButton).ToBeDisabledAsync();
        await Expect(settings.ResetToBuiltInButton).ToBeVisibleAsync();
        foreach (var card in ProjectSettingsCards)
        {
            await Expect(settings.SettingsAdministratorBadge(card)).ToHaveCountAsync(0);
            await Expect(settings.SettingsAdministratorsOnly(card)).ToHaveCountAsync(0);
        }

        await Expect(settings.SaveMachinePolicyButton).ToBeVisibleAsync();
        await Expect(settings.DownloadCaButton).ToBeVisibleAsync(new() { Visible = certificates });

        await Step(4, "Look at the Secrets section");
        foreach (var heading in new[] { "Allowed levels", "Key-encryption keys" })
        {
            await Expect(settings.CardHeading(heading, 3)).ToBeVisibleAsync();
        }

        // The card of a level that is left out stays while the project has a customer key or a recipient.
        foreach (var (level, heading) in new[] { ("BYOK", "Bring your own key"), ("HYOK", "Recipients (HYOK)") })
        {
            if (Target.IsMock || await settings.ShowsLevelAsync(level))
            {
                await Expect(settings.CardHeading(heading, 3)).ToBeVisibleAsync();
            }
        }

        await Expect(settings.AllowLevel("Public")).ToBeCheckedAsync();
        await Expect(settings.AllowLevel("Public")).ToBeDisabledAsync();
        await Expect(settings.SaveSecretsPolicyButton).ToBeDisabledAsync();
    }

    // SET-PRJ-02: Administrator changes the project description and it shows on the organization overview.
    // In a disposable project without a description: 501 characters are refused by the form, exactly 500 are saved and
    // kept after a reload, the organization overview's card shows the text and carries the whole of it in its title,
    // and clearing the description saves an empty one. The two lengths come from the JSON model
    // (SettingsProjectTests.json).
    [Test]
    [MethodDataSource(nameof(DescriptionLengths))]
    [TestCase(39)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Settings_SaveDescription_ShowsOnOrganizationOverview(DescriptionLengthsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var project = await CreateDisposableProjectAsync();
        var settings = new ProjectSettingsPage(App, project);
        await Step(1, "Open the new project's Settings");
        await settings.OpenAsync();
        await Expect(settings.Description).ToHaveValueAsync(string.Empty);
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();

        await Step(2, "Fill \"Description\" with 501 characters");
        await settings.Description.FillAsync(PlatformData.Text(model.Refused));
        await Expect(settings.DescriptionError).ToBeVisibleAsync();
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();

        await Step(3, "Fill a description of 500 characters and click \"Save description\"");

        // Ends with " (at-<runId>)".
        var description = PlatformData.Text(model.Saved);
        await settings.Description.FillAsync(description);
        await Expect(settings.DescriptionError).ToHaveCountAsync(0);
        await settings.SaveDescriptionButton.ClickAsync();
        await Expect(App.Toast("Description saved")).ToBeVisibleAsync();
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();

        await Step(4, "Reload Settings");
        await settings.OpenAsync();
        await Expect(settings.Description).ToHaveValueAsync(description);
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();

        await Step(5, "Open the organization overview");
        var overview = new OrganizationOverview(App, project);
        await overview.OpenAsync();

        // The card clamps the text to two lines by CSS only, so its text is the whole description.
        await Expect(overview.ProjectCardDescription(project.Project)).ToHaveTextAsync(description);
        await Expect(overview.ProjectCardDescription(project.Project)).ToHaveAttributeAsync("title", description);

        await Step(6, "Clear \"Description\" on Settings, click \"Save description\" and reload");

        // A page load in between, so the toast of the first save is gone.
        await settings.OpenAsync();
        await settings.Description.FillAsync(string.Empty);
        await settings.SaveDescriptionButton.ClickAsync();
        await Expect(App.Toast("Description saved")).ToBeVisibleAsync();

        await settings.OpenAsync();
        await Expect(settings.Description).ToHaveValueAsync(string.Empty);
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();
    }

    // SET-PRJ-03: A Reader sees the project settings read-only.
    // Exactly a Reader of the project: the role and the description as text, without Members and without the form; the
    // project settings disabled, each of their cards marked "Administrator", without "Save project settings" and the
    // resets; Machine authentication and the Secrets section (opened through settings#secrets, scrolled into view and
    // focused) marked "Administrator", with disabled fields and no administrator action. The CA download stays for
    // everyone.
    [Test]
    [TestCase(41)]
    [NoInputModel("It only opens the project's Settings as a Reader and looks at the read-only cards.")]
    [UserRole(Role.Reader)]
    public async Task Settings_OpenAsReader_ShowsEverythingReadOnly()
    {
        var settings = new ProjectSettingsPage(App, Routes);
        await Step(1, "Open the project's Settings");
        await settings.OpenAsync();

        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Reader");
        await Expect(settings.ProjectTerm("Members")).ToHaveCountAsync(0);
        await Expect(settings.ProjectValue("Description")).ToHaveTextAsync(NotBlank());
        await Expect(settings.Description).ToHaveCountAsync(0);
        await Expect(settings.SaveDescriptionButton).ToHaveCountAsync(0);

        await Step(2, "Look at the Annotations, Dates and Annotation types cards");
        await ExpectProjectSettingsCardsReadOnlyAsync(settings);
        await ExpectProjectSettingsActionsHiddenAsync(settings);

        await Step(3, "Look at Machine authentication and Certificate authority");
        await Expect(settings.MachinePolicyAdministratorBadge).ToBeVisibleAsync();
        await Expect(settings.MachinePolicyAdministratorsOnly).ToBeVisibleAsync();
        await Expect(settings.SaveMachinePolicyButton).ToHaveCountAsync(0);

        // A deployment may leave out the cards of what it doesn't offer (424-607); the mock shows them all.
        var certificates = Target.IsMock || await settings.ShowsCertificateMachinesAsync();
        await Expect(settings.DownloadCaButton).ToBeVisibleAsync(new() { Visible = certificates });

        await Step(4, "Open Settings#secrets");
        await settings.OpenAsync("secrets");
        await Expect(settings.SecretsSection).ToBeInViewportAsync();
        await Expect(settings.SecretsSection).ToBeFocusedAsync();
        await Expect(settings.AllowedLevelsAdministratorBadge).ToBeVisibleAsync();
        await Expect(settings.AllowLevel("Standard")).ToBeDisabledAsync();
        await Expect(settings.DefaultSecretLevel).ToBeDisabledAsync();
        if (Target.IsMock || await settings.ShowsLevelAsync("BYOK"))
        {
            await Expect(settings.CustomerKeyUri).ToBeDisabledAsync();
        }

        await Step(5, "Look for the administrator actions of the Secrets section");
        foreach (var action in new[] { "Save secrets policy", "Rotate now", "Save key", "Verify", "Add recipient" })
        {
            await Expect(settings.SecretsButton(action)).ToHaveCountAsync(0);
        }
    }

    // SET-PRJ-04: A Contributor sees the project settings read-only.
    // Exactly a Contributor of the project (the role does not follow an Owner role of the organization): the role and
    // the description as text; the project settings disabled, each of their cards marked "Administrator" with "Only
    // Administrators change the project settings.", without "Save project settings", "Use the default" and the resets;
    // Machine authentication and the Secrets section without any administrator action.
    [Test]
    [TestCase(61)]
    [NoInputModel("It only opens the project's Settings as a Contributor and looks at the read-only cards.")]
    [UserRole(Role.Contributor)]
    public async Task Settings_OpenAsContributor_ShowsProjectSettingsReadOnly()
    {
        var settings = new ProjectSettingsPage(App, Routes);
        await Step(1, "Open the project's Settings");
        await settings.OpenAsync();

        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Contributor");
        await Expect(settings.ProjectTerm("Members")).ToHaveCountAsync(0);
        await Expect(settings.ProjectValue("Description")).ToHaveTextAsync(NotBlank());
        await Expect(settings.SaveDescriptionButton).ToHaveCountAsync(0);

        await Step(2, "Look at the Annotations, Dates and Annotation types cards");
        await ExpectProjectSettingsCardsReadOnlyAsync(settings);

        await Step(3, "Look for the actions of the project settings");
        await ExpectProjectSettingsActionsHiddenAsync(settings);

        await Step(4, "Look at Machine authentication and the Secrets section");
        await Expect(settings.MachinePolicyAdministratorBadge).ToBeVisibleAsync();
        await Expect(settings.MachinePolicyAdministratorsOnly).ToBeVisibleAsync();
        await Expect(settings.AllowLevel("Standard")).ToBeDisabledAsync();
        await Expect(settings.SaveMachinePolicyButton).ToHaveCountAsync(0);
        foreach (var action in new[] { "Save secrets policy", "Rotate now", "Add recipient" })
        {
            await Expect(settings.SecretsButton(action)).ToHaveCountAsync(0);
        }
    }

    // Below Administrator, the cards: the fields of the project settings disabled, each card with the badge
    // "Administrator" and its text.
    private static async Task ExpectProjectSettingsCardsReadOnlyAsync(ProjectSettingsPage settings)
    {
        var types = settings.ProjectTypes;
        foreach (var card in ProjectSettingsCards)
        {
            await Expect(settings.SettingsAdministratorBadge(card)).ToBeVisibleAsync();
            await Expect(settings.SettingsAdministratorsOnly(card)).ToBeVisibleAsync();
        }

        await Expect(settings.DefaultTimeZone.Button).ToBeDisabledAsync();
        await Expect(settings.DateFormat.Combobox).ToBeDisabledAsync();
        await Expect(types.Name(PlatformData.Execution)).ToBeDisabledAsync();
        await Expect(types.Color(PlatformData.Execution)).ToBeDisabledAsync();
    }

    // Below Administrator, the actions: none of an Administrator's (Save, the resets, "Use the default").
    private static async Task ExpectProjectSettingsActionsHiddenAsync(ProjectSettingsPage settings)
    {
        var types = settings.ProjectTypes;
        await Expect(settings.SaveSettingsButton).ToHaveCountAsync(0);
        await Expect(settings.ResetToBuiltInButton).ToHaveCountAsync(0);
        await Expect(types.Reset(PlatformData.Execution)).ToHaveCountAsync(0);
        await Expect(settings.UseDefaultTimeZoneButton).ToHaveCountAsync(0);
        await Expect(settings.UseDefaultDateFormatButton).ToHaveCountAsync(0);
    }

    [GeneratedRegex("^(Owner|Administrator)$")]
    private static partial Regex AdministratorRole();

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex MemberCount();

    [GeneratedRegex(@"\S")]
    private static partial Regex NotBlank();
}
