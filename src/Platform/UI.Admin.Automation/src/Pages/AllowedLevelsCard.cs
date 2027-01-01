using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The card "Allowed levels" of the Secrets section (settings#secrets; components/secrets/SecretsPolicyCard.vue): a row
// per level (Public, Standard, HSM, BYOK, HYOK) with its switch "Allow <level>", its badge, its cost, its description
// and, for HSM, BYOK and HYOK, what it needs ("Needs: …"); then "Default secret level" (only the allowed secret levels),
// the group "Only these machines get secrets" with its two checkboxes and, for Administrators, "Save secrets policy"
// (disabled until something changed). A refused save shows an alert in the card and no toast: a level that keys still
// carry is a warning "<Level> is still in use" with a link "<count> in <view>" per view, anything else an error alert
// with the API's message (and its hint). A save in another card of the section refetches the policy, which resets what
// was not saved.
// A level that the deployment doesn't offer, or that the plan of the organization doesn't include, has a disabled switch
// with the reason under the level (424-458). A test that allows it is skipped with the reason (FeatureLimits), also where
// the deployment leaves out the levels that it doesn't offer (424-607), and the box of machines that it can't have.
// "Only these machines get secrets" (424-480): no box is ticked in a new project, and every machine with a Secrets scope
// gets secrets. A box is disabled until the project enables a credential kind of its machines, so a test first enables
// one in Machine authentication, in a disposable project. "Federated machines" fits every target; a deployment may offer
// no certificates. Save asks first when more machines get secrets, and when a machine with a Secrets scope loses them.
public sealed partial class AllowedLevelsCard(App app, AppRoutes routes)
{
    // The checkboxes of "Only these machines get secrets".
    public const string CertificateMachines = "Machines with a certificate";

    public const string FederatedMachines = "Federated machines";

    // Who gets secrets, by the text below the checkboxes: with no box ticked, and with "Federated machines" ticked in a
    // project that enables ApiKey and Federated.
    public const string EveryMachineNow = "Now every machine with a Secrets scope gets secrets.";

    public const string FederatedMachinesNow = "Now only federated machines get secrets; machines with an API key do not.";

    // The confirmation of a change that gives secrets to more machines: its title, its description when these are the
    // machines with an API key, and its confirm button.
    public const string MoreMachinesTitle = "Give secrets to more machines?";

    public const string ApiKeyMachinesGain = "Machines with an API key will read secrets with Secrets.Read and write them with Secrets.Write.";

    public const string GiveSecretsLabel = "Give them secrets";

    // The confirmation of a change that takes secrets from machines; it names them, and is not asked when there are none.
    public const string FewerMachinesTitle = "Stop giving secrets to some machines?";

    // The alert of a save the API refused because the policy changed since the page read it (409 PolicyVersionMismatch).
    public const string PolicyChangedMeanwhile = "The policy changed meanwhile; reload the page and try again.";

    private readonly ProjectSettingsPage settings = new(app, routes);

    public ILocator Root => settings.AllowedLevelsCard;

    // The combobox of the level new secrets get; its options are the allowed secret levels by their labels.
    public ILocator DefaultSecretLevel => settings.DefaultSecretLevel;

    public ILocator SecretMachines => Root.GetByRole(AriaRole.Group, new() { Name = "Only these machines get secrets", Exact = true });

    // Who gets secrets by the saved policy: "Now …".
    public ILocator WhoGetsSecrets => SecretMachines.GetByTestId("secret-delivery-summary").Locator("p").First;

    // Who gets secrets once the picked boxes are saved: "After you save, …"; there only while they differ from the saved.
    public ILocator WhoGetsSecretsAfterSave => SecretMachines.GetByTestId("secret-delivery-summary").Locator("p").Nth(1);

    public ILocator SaveButton => settings.SaveSecretsPolicyButton;

    public ConfirmDialog MoreMachinesDialog => new(app, MoreMachinesTitle);

    public ConfirmDialog FewerMachinesDialog => new(app, FewerMachinesTitle);

    // The card's error alert (role alert) of a refused save other than a level in use: its text is the API's message and
    // its hint.
    public ILocator ErrorText => settings.SecretsPolicyRefusal;

    // The text after the title of the warning of a level in use, before its links.
    public ILocator InUseIntro => Root.GetByText("Move these keys to another level first:", new() { Exact = true });

    // The switch "Allow <level>", by the level's label (Public, Standard, HSM, BYOK, HYOK) or its API name.
    public ILocator Allow(string level)
    {
        return settings.AllowLevel(level);
    }

    // A checkbox of "Only these machines get secrets": CertificateMachines or FederatedMachines.
    public ILocator SecretMachine(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return SecretMachines.GetByRole(AriaRole.Checkbox, new() { Name = label, Exact = true });
    }

    // The row of a level: its switch, badge, cost, description and requirement.
    public ILocator Level(string level)
    {
        return Allow(level).Locator("xpath=ancestor::li[1]");
    }

    // What the level needs, "Needs: <requirement>" (HSM, BYOK and HYOK; none for Public and Standard).
    public ILocator Requirement(string level)
    {
        return Level(level).GetByText(Needs());
    }

    // An option of the open "Default secret level" by the level's label ("Standard", "HSM", "BYOK", "HYOK").
    public ILocator DefaultSecretLevelOption(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return app.Page.GetByRole(AriaRole.Option, new() { Name = label, Exact = true });
    }

    // The title of the warning of a level in use, by the level's API name ("Standard", "Hsm", "Byok", "Hyok").
    public ILocator InUseTitle(string level)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(level);
        return Root.GetByText($"{level} is still in use", new() { Exact = true });
    }

    // A link of the warning of a level in use, "<count> in <view>", to the view's values store filtered by the level.
    public ILocator InUseLink(int count, string view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        return Root.GetByRole(AriaRole.Link, new() { Name = $"{count} in {view}", Exact = true });
    }

    // Picks the default secret level by its label: expects it among the offered (allowed) levels, picks it and waits
    // until the select shows it; save it with SaveAsync.
    public async Task SelectDefaultSecretLevelAsync(string label)
    {
        await DefaultSecretLevel.ClickAsync();
        var option = DefaultSecretLevelOption(label);
        await Expect(option).ToBeVisibleAsync();
        await option.ClickAsync();
        await Expect(DefaultSecretLevel).ToHaveTextAsync(label);
    }

    // Skips the test when the card leaves the level out, because the deployment doesn't offer it: for a test that looks at
    // the level, its card or its key before it allows it.
    public async Task SkipWithoutLevelAsync(string level)
    {
        await settings.SkipWithoutLevelAsync(level);
    }

    // Saves and waits for the toast "Secrets policy saved".
    public async Task SaveAsync()
    {
        await settings.SaveSecretsPolicyAsync();
    }

    // Saves a change that the API refuses, and returns once the card shows why (ErrorText), which the test checks. The
    // test is skipped when the reason is that the deployment or the plan keeps the level from the project.
    public async Task SaveRefusedAsync()
    {
        await SaveButton.ClickAsync();
        await Expect(ErrorText).ToBeVisibleAsync();
        FeatureLimits.SkipWhenRefused(await ErrorText.InnerTextAsync());
    }

    // Allows a level that the deployment may not offer (HSM needs an HSM provider): turns "Allow <level>" on, saves,
    // and returns once the toast "Secrets policy saved" showed. The test is skipped with the reason when the deployment
    // or the plan of the organization keeps the level from the project; any other refusal fails it.
    public async Task AllowLevelOrSkipAsync(string level)
    {
        await settings.AllowLevelAsync(level);
        await SaveAsync();
    }

    [GeneratedRegex("^Needs: ")]
    private static partial Regex Needs();
}
