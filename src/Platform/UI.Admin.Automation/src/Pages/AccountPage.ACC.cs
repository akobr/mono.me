using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The Access section's part of /account: the profile card, top to bottom the signed-in user's name and e-mail (of the
// sign-in, AuthKit's), and the account id with its "Copy to clipboard" (no toast: the id is no secret), next to "Sign
// out". And the card "Agreements" (424-279, 424-357), there when the account accepted the agreements or the deployment
// asks for them: under its heading how the account signed up ("You signed up as a business." or "… as a private
// person."), then every acceptance, newest first, each two lines: what was accepted and in which capacity ("Customer
// License Agreement 0.1 and Data Processing Agreement 0.1 as a business", a private person's without the DPA), and
// "Accepted <date and time> <how>" ("when you created your organization", "when you joined the exhibition", "when you
// signed in", "when you switched to business"). Its footer has "Switch to business" for a private person
// (SwitchToBusinessDialog), and for a business the note that only the operator changes it back.
// And the card "AI apps" (424-335), there when the deployment lets a person allow an app to write: the apps that may
// write for the person, newest first, each an item with the project "<org>.<project>" (a link to its annotations), the
// app's client id as plain text, "Allowed <when> · ends <when>" and "Revoke <org>.<project>", which asks first
// (ConfirmDialog "Revoke write access to <org>.<project>?") and toasts "Write access revoked"; "You let no app write."
// without any, and in the footer that the apps the operator trusts are not listed.
public sealed partial class AccountPage
{
    public const string SignedUpAsBusinessText = "You signed up as a business.";

    public const string SignedUpAsPrivatePersonText = "You signed up as a private person.";

    public const string ToPrivatePersonText = "To change to a private person, ask the operator of the platform.";

    public const string AiAppsText = "The apps you let write for you, each in one project.";

    public const string RevokeAiAppText = "The next change of this app is refused. It can still read, and it can ask you again.";

    // The confirm button of the dialog that revokes an app.
    public const string RevokeLabel = "Revoke";

    // The toast of an app that was revoked.
    public const string AiAppRevokedText = "Write access revoked";

    // The profile card, the copy button's nearest Nuxt UI card (data-slot="root").
    public ILocator ProfileCard => CopyAccountIdButton.Locator("xpath=ancestor::*[@data-slot='root'][1]");

    // The first line of the profile: the user's name.
    public ILocator ProfileName => ProfileCard.Locator("p").Nth(0);

    // The second line of the profile: the user's e-mail.
    public ILocator ProfileEmail => ProfileCard.Locator("p").Nth(1);

    // The account id: the line of its copy button.
    public ILocator AccountId => CopyAccountIdButton.Locator("xpath=..");

    public ILocator AgreementsCard => Card("Agreements");

    // The line under the card's heading: SignedUpAsBusinessText or SignedUpAsPrivatePersonText.
    public ILocator SignedUpLine => AgreementsCard.Locator("[data-slot='header'] p");

    // The acceptances of the account, newest first.
    public ILocator Acceptances => AgreementsCard.GetByRole(AriaRole.Listitem);

    // The footer's button of a private person.
    public ILocator SwitchToBusinessButton => AgreementsCard.GetByRole(AriaRole.Button, new() { Name = "Switch to business", Exact = true });

    // The footer's note of a business.
    public ILocator ToPrivatePersonNote => AgreementsCard.GetByText(ToPrivatePersonText, new() { Exact = true });

    public ILocator AiAppsCard => Card("AI apps");

    // The apps that may write for the person, newest first; the text without any is an item too, without a button.
    public ILocator AiApps => AiAppsCard.GetByRole(AriaRole.Listitem).Filter(new() { Has = app.Page.GetByRole(AriaRole.Button) });

    // The first line of an acceptance (Acceptances.Nth(n)): the documents with their versions, and the capacity.
    public static ILocator AcceptanceDocuments(ILocator acceptance)
    {
        ArgumentNullException.ThrowIfNull(acceptance);
        return acceptance.Locator("p").Nth(0);
    }

    // The second line of an acceptance: "Accepted <date and time> <how>".
    public static ILocator AcceptanceWhen(ILocator acceptance)
    {
        ArgumentNullException.ThrowIfNull(acceptance);
        return acceptance.Locator("p").Nth(1);
    }

    // The app that may write in the project "<org>.<project>".
    public ILocator AiApp(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return AiApps.Filter(new() { Has = app.Page.GetByRole(AriaRole.Button, new() { Name = $"Revoke {project}", Exact = true }) });
    }

    // The client id of the app that may write in the project.
    public ILocator AiAppClientId(string project)
    {
        return AiApp(project).Locator("p").Nth(1);
    }

    // "Allowed <when> · ends <when>" of the app that may write in the project.
    public ILocator AiAppTimes(string project)
    {
        return AiApp(project).Locator("p").Nth(2);
    }

    // The account id as the card shows it.
    public async Task<string> AccountIdAsync()
    {
        return (await AccountId.InnerTextAsync()).Trim();
    }

    // Clicks "Switch to business" and returns its confirmation once it shows.
    public async Task<SwitchToBusinessDialog> OpenSwitchToBusinessAsync()
    {
        await SwitchToBusinessButton.ClickAsync();
        var dialog = new SwitchToBusinessDialog(app);
        await Expect(dialog.Root).ToBeVisibleAsync();
        return dialog;
    }

    // Clicks "Revoke <org>.<project>" of an AI app and returns its confirmation once it shows; ConfirmAsync(RevokeLabel)
    // revokes the app.
    public async Task<ConfirmDialog> OpenRevokeAiAppAsync(string project)
    {
        await AiApp(project).GetByRole(AriaRole.Button).ClickAsync();
        var dialog = new ConfirmDialog(app, $"Revoke write access to {project}?");
        await dialog.ExpectOpenAsync();
        return dialog;
    }
}
