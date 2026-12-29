using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// AI Apps (424-335): a person lets an AI app write for them in one project, on /account/ai-apps with the code the app
// shows, and takes it back with Revoke on the Account page. Mock only: a request comes from an app that is connected
// through the MCP server, which no test has, and in the mock one waits for acme.billing under a fixed code that never
// ends. In the default dataset Ada Lovelace is the Owner of acme and acme.billing, and another app may write in
// acme.shipping since 5 hours. The mock keeps its data in the tab, so nothing is left to restore.
[Area(Area.Access)]
public sealed class AiAppTests : PlatformTest
{
    private const string WaitingRequest = "a write request of an AI app, which only an app connected through the MCP server makes";

    // The code of the mock's request, and the app that asks with it.
    private const string RequestCode = "482-915-037";
    private const string RequestClientId = "https://assistant.example.com/.well-known/oauth-client/workspace-connector.json";

    // Where the mock's other app may write already.
    private const string AllowedProject = "acme.shipping";

    // Grace Hopper, a Contributor of the project of the request.
    private const string OtherMemberId = "user_01MOCKGRACE";

    // The project of the request: "acme.billing".
    private string RequestProject => $"{Routes.Organization}.{Routes.Project}";

    // ACC-AIA-01: A person lets an AI app write in a project for the time they choose.
    // The app's link opens the question with what to compare: the app's id, the project with the own role and the code.
    // Of the four durations "1 day" is chosen at first; with "8 hours" Allow opens the Account page, whose card "AI
    // apps" lists the app with its end next to the one that was there. The address with the code is left for good.
    [Test]
    [TestCase(586)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_LinkOfAnApp_AllowedForTheChosenTime()
    {
        var organizations = new OrganizationsPage(App, Routes);
        var page = new AiAppsPage(App, Routes);
        var account = new AccountPage(App, Routes);

        await Step(1, "Open the Organizations page, then the link of the app with its code");
        await organizations.OpenAsync();
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await Expect(page.ClientId).ToHaveTextAsync(RequestClientId);

        // An app names itself, so its id is never a link to follow.
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = RequestClientId })).ToHaveCountAsync(0);
        await Expect(page.Project).ToContainTextAsync(RequestProject);
        await Expect(page.Project).ToContainTextAsync("Your role: Owner");
        await Expect(page.Code).ToHaveTextAsync(RequestCode);
        await Expect(page.DurationGroup.GetByRole(AriaRole.Radio)).ToHaveCountAsync(AiAppsPage.Durations.Count);
        foreach (var duration in AiAppsPage.Durations)
        {
            await Expect(page.Duration(duration)).ToBeCheckedAsync(new() { Checked = duration == AiAppsPage.DefaultDuration });
        }

        await Expect(page.End).ToBeVisibleAsync();
        await Expect(page.RefuseLink).ToBeVisibleAsync();
        await Expect(page.AllowButton).ToBeEnabledAsync();

        await Step(2, "Choose \"8 hours\"");
        var dayEnd = await page.End.InnerTextAsync();
        await page.ChooseDurationAsync("8 hours");
        await Expect(page.Duration(AiAppsPage.DefaultDuration)).Not.ToBeCheckedAsync();

        // At once: a minute later the time changes by itself.
        await Expect(page.End).Not.ToHaveTextAsync(dayEnd, new() { Timeout = 2_000 });

        await Step(3, "Click \"Allow\"");
        await page.AllowButton.ClickAsync();
        await Expect(App.Toast(AiAppsPage.AllowedText(RequestProject))).ToBeVisibleAsync();
        await App.ExpectAtAsync(Routes.Account);
        await Expect(account.AiAppsCard.GetByText(AccountPage.AiAppsText, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(account.AiApps).ToHaveCountAsync(2);
        await Expect(account.AiAppClientId(RequestProject)).ToHaveTextAsync(RequestClientId);

        // Rounded to seconds, then cut to hours: 8 in the first half second after Allow, then 7.
        await Expect(account.AiAppTimes(RequestProject)).ToHaveTextAsync(new Regex(@"Allowed .+ · ends in [78] hours\s*$"));
        await Expect(account.AiApp(AllowedProject)).ToHaveCountAsync(1);

        await Step(4, "Go back in the browser");

        // Not to the page with the code.
        await Page.GoBackAsync();
        await App.ExpectAtAsync(Routes.Organizations);
        await Expect(organizations.Organization(Routes.Organization)).ToBeVisibleAsync();
    }

    // ACC-AIA-02: Revoke ends the write access of an AI app, and the audit of the organization keeps both.
    // The Account page asks before it revokes, and Cancel changes nothing. Revoke takes the app off the card, the
    // organization's audit has "Write consent given" and "Write consent revoked" with the app's id and its end, and the
    // code of the link worked only once.
    [Test]
    [TestCase(587)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_Revoke_EndsTheAccessAndIsAudited()
    {
        var page = new AiAppsPage(App, Routes);
        var account = new AccountPage(App, Routes);

        await Step(1, "Open the link of the app and click \"Allow\"");
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await page.AllowButton.ClickAsync();
        await App.ExpectAtAsync(Routes.Account);
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(1);

        await Step(2, "Click \"Revoke\" of the app, then \"Cancel\"");
        var dialog = await account.OpenRevokeAiAppAsync(RequestProject);
        await Expect(dialog.Description).ToHaveTextAsync(AccountPage.RevokeAiAppText);
        await Expect(dialog.Root.GetByText(RequestClientId, new() { Exact = true })).ToBeVisibleAsync();
        await dialog.CancelAsync();
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(1);

        await Step(3, "Click \"Revoke\" again and confirm it");
        dialog = await account.OpenRevokeAiAppAsync(RequestProject);
        await dialog.ConfirmAsync(AccountPage.RevokeLabel);
        await Expect(App.Toast(AccountPage.AiAppRevokedText)).ToBeVisibleAsync();
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(0);
        await Expect(account.AiApp(AllowedProject)).ToHaveCountAsync(1);

        await Step(4, "Open the audit of the organization");
        var audit = new OrganizationAuditPage(App, Routes);
        await audit.OpenAsync();
        foreach (var action in (string[])["Write consent given", "Write consent revoked"])
        {
            var row = audit.RowsOf(action);
            await Expect(row).ToHaveCountAsync(1);
            await Expect(OrganizationAuditPage.Cell(row, OrganizationAuditPage.ProjectColumn)).ToHaveTextAsync(Routes.Project);
            await Expect(OrganizationAuditPage.Cell(row, OrganizationAuditPage.TargetColumn)).ToContainTextAsync(RequestClientId);
            await Expect(OrganizationAuditPage.Cell(row, OrganizationAuditPage.ChangeColumn)).ToContainTextAsync(new Regex(@"until \d{4}-\d{2}-\d{2} \d{2}:\d{2}"));
            await Expect(OrganizationAuditPage.Cell(row, OrganizationAuditPage.ActorColumn)).ToContainTextAsync("Ada Lovelace");
        }

        // What was revoked has nothing after it.
        await Expect(OrganizationAuditPage.Cell(audit.RowsOf("Write consent revoked"), OrganizationAuditPage.ChangeColumn).GetByText("none", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(OrganizationAuditPage.Cell(audit.RowsOf("Write consent given"), OrganizationAuditPage.ChangeColumn).GetByText("none", new() { Exact = true })).ToHaveCountAsync(0);

        await Step(5, "Open the link of the app again");
        await App.GotoAsync(Routes.AiApps(RequestCode));
        await Expect(page.NoRequestAlert).ToBeVisibleAsync();
        await Expect(page.NoRequestAlert).ToContainTextAsync("You're signed in as ada@example.com.");
        await Expect(page.AllowButton).ToHaveCountAsync(0);
    }

    // ACC-AIA-03: A code can be typed, a wrong one is refused with the reason, and Don't allow sends nothing.
    // Without a link the page has a field for the code. It tells a code of letters (a device's, which gives full access)
    // from one with too few digits, and one that nobody waits for; the right one finds the request however its digits are
    // grouped. "Don't allow" only leaves: the request still waits, and the app may not write.
    [Test]
    [TestCase(588)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_TypedCode_IsCheckedAndCanBeRefused()
    {
        var page = new AiAppsPage(App, Routes);
        var account = new AccountPage(App, Routes);
        await InstallRequestRecorderAsync();

        await Step(1, "Open the page \"AI apps\" without a code");
        await page.OpenAsync();
        await Expect(page.ContinueButton).ToBeVisibleAsync();

        await Step(2, "Type \"BCDF-GHJK\" and press Enter");
        await page.EnterCodeAsync("BCDF-GHJK");
        await Expect(page.CodeError).ToHaveTextAsync(AiAppsPage.LettersError);

        await Step(3, "Replace the text with \"482-915\" and press Enter");
        await page.EnterCodeAsync("482-915");
        await Expect(page.CodeError).ToHaveTextAsync(AiAppsPage.DigitsError);

        await Step(4, "Replace the text with \"111-222-333\" and press Enter");
        await page.EnterCodeAsync("111-222-333");
        await Expect(page.NoRequestAlert).ToBeVisibleAsync();
        await Expect(page.CodeError).ToHaveCountAsync(0);
        await Expect(page.CodeField).ToBeFocusedAsync();

        await Step(5, "Replace the text with \"482 915 037\" and press Enter");
        await page.EnterCodeAsync("482 915 037");
        await Expect(page.Question(RequestProject)).ToBeVisibleAsync();

        // The question takes the place of the field, and its focus; the address has the code as the app shows it.
        await Expect(page.Question(RequestProject)).ToBeFocusedAsync();
        await ExpectAddressOfTheRequestAsync();

        await Step(6, "Click \"Don't allow\"");
        await page.RefuseLink.ClickAsync();
        await App.ExpectAtAsync(Routes.Account);
        await Expect(account.AiApp(AllowedProject)).ToHaveCountAsync(1);
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(0);
        await ExpectNothingAllowedAsync();

        await Step(7, "Open the link of the app with its code");
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await Expect(page.AllowButton).ToBeEnabledAsync();
    }

    // ACC-AIA-04: Letting an app write needs a recent sign-in, and the chosen time survives it.
    // With a sign-in older than the API's window, Allow asks "Confirm it's you" first. Cancel leaves the page as it was;
    // the sign-in again comes back to the request with the chosen duration, and nothing is allowed until the person
    // clicks Allow once more.
    [Test]
    [TestCase(589)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_StaleSignIn_IsConfirmedFirst()
    {
        const string duration = "7 days";
        var page = new AiAppsPage(App, Routes);
        var account = new AccountPage(App, Routes);
        var confirmation = new StepUpDialog(App);
        await InstallRequestRecorderAsync();

        await Step(1, "Open the link of the app with a sign-in that is not recent, choose \"7 days\" and click \"Allow\"");
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await MockApi.MakeSignInStaleAsync();
        await page.ChooseDurationAsync(duration);
        await page.AllowButton.ClickAsync();
        await Expect(confirmation.Root).ToBeVisibleAsync();

        await Step(2, "Click \"Cancel\"");
        await confirmation.CancelAsync();
        await Expect(page.AllowButton).ToBeFocusedAsync();
        await Expect(page.Duration(duration)).ToBeCheckedAsync();
        await ExpectNothingAllowedAsync();

        await Step(3, "Click \"Allow\" again, then \"Sign in again\"");
        await page.AllowButton.ClickAsync();
        await Expect(confirmation.Root).ToBeVisibleAsync();
        var navigations = RecordMainFrameNavigations();
        await confirmation.SignInAgainButton.ClickAsync();
        await Expect(App.Toast(StepUpDialog.SignedInAgainText)).ToBeVisibleAsync();
        await ExpectSignedInThroughCallbackAsync(navigations);
        await App.ExpectAtAsync(Routes.AiApps());
        await App.ExpectQueryAsync("code", RequestCode);
        await Expect(page.Question(RequestProject)).ToBeVisibleAsync();
        await Expect(page.Duration(duration)).ToBeCheckedAsync();
        await ExpectNothingAllowedAsync();

        await Step(4, "Click \"Allow\"");
        await page.AllowButton.ClickAsync();
        await App.ExpectAtAsync(Routes.Account);

        // Seven days as the browser words them: "next week", or "in 6 days" once a moment has passed.
        await Expect(account.AiAppTimes(RequestProject)).ToHaveTextAsync(new Regex(@"ends (next week|in 6 days)\s*$"));
    }

    // ACC-AIA-05: A signed-out person opens an app's link and comes back to the request after the sign-in.
    [Test]
    [TestCase(590)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_SignedOutLink_ReturnsToTheRequest()
    {
        var page = new AiAppsPage(App, Routes);

        await Step(1, "Open the Organizations page and sign out");
        await new OrganizationsPage(App, Routes).OpenAsync();
        await App.SignOutAsync();
        await Expect(new LoginPage(App).ContinueWithAuthKit).ToBeVisibleAsync();

        await Step(2, "Open the link of the app with its code");
        var navigations = RecordMainFrameNavigations();
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await ExpectAddressOfTheRequestAsync();
        await ExpectSignedInThroughCallbackAsync(navigations);
        await Expect(page.Code).ToHaveTextAsync(RequestCode);
        await Expect(page.Duration(AiAppsPage.DefaultDuration)).ToBeCheckedAsync();
        await Expect(page.AllowButton).ToBeEnabledAsync();
    }

    // ACC-AIA-06: A person who may not write in the project can't let an app write there.
    // Somebody takes the person out of the project while the question is open: Allow is refused, and the page names the
    // role it needs in place of the durations and of Allow. A page load reads the role again and says the same at once.
    [Test]
    [TestCase(591)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_RoleTooLow_CannotAllow()
    {
        var page = new AiAppsPage(App, Routes);

        await Step(1, "Open the link of the app, and let another Owner take you out of the project meanwhile");
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await MockApi.RemoveOwnMembershipAsync(OtherMemberId);
        await Expect(page.AllowButton).ToBeEnabledAsync();

        await Step(2, "Click \"Allow\"");
        await page.AllowButton.ClickAsync();
        await ExpectRoleTooLowAsync(page);

        await Step(3, "Reload the page");
        await Page.ReloadAsync();
        await ExpectRoleTooLowAsync(page);

        await Step(4, "Click \"Don't allow\"");
        await page.RefuseLink.ClickAsync();
        await App.ExpectAtAsync(Routes.Account);
        var account = new AccountPage(App, Routes);
        await Expect(account.AiApp(AllowedProject)).ToHaveCountAsync(1);
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(0);
    }

    // ACC-AIA-07: No app is let to write in a deleted project, and the page says why.
    // Somebody deletes the project while the question is open: Allow is refused with the API's text (when it was deleted
    // and until when it can be restored), the page stays, and Allow keeps the focus.
    [Test]
    [TestCase(592)]
    [MockOnly(WaitingRequest)]
    public async Task AiApps_DeletedProject_IsRefusedWithTheReason()
    {
        var page = new AiAppsPage(App, Routes);

        await Step(1, "Open the link of the app, and let somebody delete the project meanwhile");
        await page.OpenRequestAsync(RequestCode, RequestProject);
        await MockApi.DeleteProjectAsync();
        await Expect(page.Question(RequestProject)).ToBeVisibleAsync();

        await Step(2, "Click \"Allow\"");
        await page.AllowButton.ClickAsync();
        const string time = @"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}Z";
        await Expect(page.RefusedDescription).ToContainTextAsync(new Regex($@"^The project '{Regex.Escape(RequestProject)}' was deleted on {time}; it is restorable until {time}\."));
        await App.ExpectAtAsync(Routes.AiApps());
        await Expect(page.AllowButton).ToBeFocusedAsync();

        await Step(3, "Open the Account page");
        var account = new AccountPage(App, Routes);
        await account.OpenAsync();
        await Expect(account.AiApp(AllowedProject)).ToHaveCountAsync(1);
        await Expect(account.AiApp(RequestProject)).ToHaveCountAsync(0);
    }

    // The page's address with the code of the request, as the app shows it. An assertion of its own, not
    // App.ExpectQueryAsync: a recording counts only these as a check of what the case promises.
    private Task ExpectAddressOfTheRequestAsync() =>
        Expect(Page).ToHaveURLAsync(new Regex($@"/account/ai-apps\?(?:[^#]*&)?code={RequestCode}(?:[&#]|$)"));

    // The role the page asks for, in place of what it takes to allow the app.
    private async Task ExpectRoleTooLowAsync(AiAppsPage page)
    {
        await Expect(page.RoleTooLowAlert(RequestProject)).ToBeVisibleAsync();
        await Expect(page.AllowButton).ToHaveCountAsync(0);
        await Expect(page.DurationGroup).ToHaveCountAsync(0);
        await Expect(page.RefuseLink).ToBeVisibleAsync();
    }

    // The page sent no approval since its last load (InstallRequestRecorderAsync first).
    private async Task ExpectNothingAllowedAsync()
    {
        var approvals = (await RecordedRequestsAsync()).Where(request => request.Path.EndsWith("/access/write-consents/approve", StringComparison.Ordinal));
        await Assert.That(approvals).IsEmpty();
    }
}
