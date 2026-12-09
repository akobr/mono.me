using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Pages;
using _42.Platform.UI.Admin.AutomationTests.Support;
using _42.Testing.UI.Automation;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The agreements of Sign In and Account (ACC-SGN-14 and ACC-SGN-17; 424-279, 424-357): the one-time question of new
// versions over the shell, and the card "Agreements" of the Account page with every acceptance and the switch of a
// private person to business. Mock only: the hook that publishes new versions of the agreements, and the new-user
// scenario, where Ada Lovelace signs up again (every pool user of a deployed target is a business, created without
// the question). A test of the new-user scenario builds its own App, because the first navigation of PlatformTest.App
// would add the default scenario.
public sealed partial class SignInTests
{
    // The documents of a business, with the mock's links.
    private static readonly (string Name, string Address)[] BusinessDocuments =
    [
        ("Customer License Agreement", "https://42for.software/legal/customer-license-agreement"),
        ("Data Processing Agreement", "https://42for.software/legal/data-processing-agreement"),
    ];

    // ACC-SGN-14: An account is asked once to accept new versions of the agreements, and the Account page lists every
    // acceptance.
    // In the default scenario Ada's account accepted version 0.1 of both agreements as a business when it created its
    // organization. Once the mock publishes 0.2 of both, the next page load asks "Our agreements changed" over the
    // shell: both documents with their links and versions, no way to dismiss it, Accept and continue or Sign out. The
    // acceptance closes it for good, and the Account page lists both acceptances, newest first.
    [Test]
    [TestCase(515)]
    [MockOnly("the hook that publishes new versions of the agreements of the mock")]
    public async Task Agreements_NewVersions_AskedOnceAndListed()
    {
        await Step(1, "Open /orgs, call window.storytellerMock.setAgreements('0.2', '0.2') and reload");
        var organizations = new OrganizationsPage(App, Routes);
        await organizations.OpenAsync();
        var agreements = new AgreementsDialog(App);
        await Expect(agreements.Root).ToHaveCountAsync(0);

        // The app loads the agreements once per page load.
        await new MockApi(App, Routes).SetAgreementsAsync("0.2", "0.2");
        await Page.ReloadAsync();
        await Expect(agreements.Root).ToBeVisibleAsync();
        await Expect(agreements.Root).ToHaveAccessibleNameAsync(AgreementsDialog.ChangedTitle);
        await Expect(agreements.Description).ToHaveTextAsync(AgreementsDialog.ChangedDescriptionText);
        await Expect(agreements.Documents).ToHaveCountAsync(BusinessDocuments.Length);
        foreach (var (name, address) in BusinessDocuments)
        {
            await Expect(agreements.Document(name)).ToHaveAttributeAsync("href", address);
            await Expect(agreements.Document(name)).ToHaveAttributeAsync("target", "_blank");
            await Expect(agreements.DocumentVersion(name)).ToHaveTextAsync("Version 0.2");
        }

        await Expect(agreements.AcceptButton).ToBeVisibleAsync();
        await Expect(agreements.SignOutButton).ToBeVisibleAsync();
        await Expect(agreements.CloseButton).ToHaveCountAsync(0);

        await Step(2, "Press Escape");

        // It can't be dismissed.
        await Page.Keyboard.PressAsync("Escape");
        await Expect(agreements.Root).ToBeVisibleAsync();

        await Step(3, "Click \"Accept and continue\"");
        await agreements.AcceptAsync();
        await App.WaitForReadyAsync();
        await Expect(App.UserMenu).ToHaveAccessibleNameAsync("User menu for Ada Lovelace");

        await Step(4, "Reload");

        // Asked once: the next page load asks nothing.
        await Page.ReloadAsync();
        await App.WaitForReadyAsync();
        await Expect(agreements.Root).ToHaveCountAsync(0);

        await Step(5, "Open /account");
        var account = new AccountPage(App, Routes);
        await account.OpenAsync();
        await Expect(account.SignedUpLine).ToHaveTextAsync(AccountPage.SignedUpAsBusinessText);
        await Expect(account.Acceptances).ToHaveCountAsync(2);
        await ExpectAcceptanceAsync(
            account.Acceptances.Nth(0),
            "Customer License Agreement 0.2 and Data Processing Agreement 0.2 as a business",
            "when you signed in");
        await ExpectAcceptanceAsync(
            account.Acceptances.Nth(1),
            "Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business",
            "when you created your organization");
    }

    // ACC-SGN-17: A private person switches to business on the Account page, and a business account can't switch back.
    // In the new-user scenario Ada signs up as a private person, so the Account page says so and offers "Switch to
    // business". Its confirmation lists the agreements of a business and says that only the operator changes it back;
    // "Sign up as a business" accepts both, and the card shows the business, the new acceptance on top and the note
    // instead of the button.
    [Test]
    [TestCase(518)]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Account_PrivatePerson_SwitchesToBusiness()
    {
        var organization = PlatformData.OrganizationKey();
        var project = PlatformData.ProjectKey();
        var created = new AppRoutes(organization, project, AppRoutes.DefaultView);

        await Step(1, "Sign up as a private person as in ACC-SGN-16, then open /account");

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, created);
        await onboarding.OpenAsync("organization");
        await onboarding.AnswerAsync(OnboardingPage.AsPrivatePerson);
        await onboarding.CreateAsync(organization, project);
        await app.ExpectAtAsync(created.Annotations);

        var account = new AccountPage(app, created);
        await account.OpenAsync();
        await Expect(account.SignedUpLine).ToHaveTextAsync(AccountPage.SignedUpAsPrivatePersonText);
        await Expect(account.SwitchToBusinessButton).ToBeVisibleAsync();
        await Expect(account.ToPrivatePersonNote).ToHaveCountAsync(0);

        await Step(2, "Click \"Switch to business\"");
        var dialog = await account.OpenSwitchToBusinessAsync();
        await Expect(dialog.Description).ToHaveTextAsync(SwitchToBusinessDialog.DescriptionText);
        await Expect(dialog.Documents).ToHaveCountAsync(BusinessDocuments.Length);
        foreach (var (name, address) in BusinessDocuments)
        {
            await Expect(dialog.Document(name)).ToHaveAttributeAsync("href", address);
            await Expect(dialog.Document(name)).ToHaveAttributeAsync("target", "_blank");
            await Expect(dialog.DocumentVersion(name)).ToHaveTextAsync("Version 0.1");
        }

        await Expect(dialog.FinalNote).ToBeVisibleAsync();
        await Expect(dialog.CancelButton).ToBeVisibleAsync();
        await Expect(dialog.ConfirmButton).ToBeVisibleAsync();

        await Step(3, "Click \"Sign up as a business\"");
        await dialog.ConfirmAsync();
        await Expect(app.Toast(SwitchToBusinessDialog.DoneText)).ToBeVisibleAsync();
        await Expect(account.SignedUpLine).ToHaveTextAsync(AccountPage.SignedUpAsBusinessText);
        await Expect(account.Acceptances).ToHaveCountAsync(2);
        await ExpectAcceptanceAsync(
            account.Acceptances.Nth(0),
            "Customer License Agreement 0.1 and Data Processing Agreement 0.1 as a business",
            "when you switched to business");
        await ExpectAcceptanceAsync(
            account.Acceptances.Nth(1),
            "Customer License Agreement 0.1 as a private person",
            "when you created your organization");

        // A business changes back only through the operator.
        await Expect(account.SwitchToBusinessButton).ToHaveCountAsync(0);
        await Expect(account.ToPrivatePersonNote).ToBeVisibleAsync();
    }

    // An acceptance of the card "Agreements": its documents and capacity exactly, and "Accepted <date and time> <how>".
    private static async Task ExpectAcceptanceAsync(ILocator acceptance, string documents, string how)
    {
        await Expect(AccountPage.AcceptanceDocuments(acceptance)).ToHaveTextAsync(documents);
        await Expect(AccountPage.AcceptanceWhen(acceptance)).ToHaveTextAsync(new Regex($"^Accepted .+ {Regex.Escape(how)}$"));
    }
}
