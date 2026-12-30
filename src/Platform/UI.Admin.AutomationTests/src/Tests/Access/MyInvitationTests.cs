using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// My Invitations: the signed-in user's /invitations with Decline and Accept of a self-invitation (the API invites any
// address, also the inviter's own, and an accepted invitation keeps a higher role), an invited user without an account,
// and the public invitation landing for a signed-out visitor.
[Area(Area.Access)]
public sealed partial class MyInvitationTests : PlatformTest
{
    // The own e-mail once the test invited it, until the invitation was declined or accepted: CleanUpAsync revokes a
    // pending self-invitation.
    private readonly HashSet<string> pendingSelfInvitations = new(StringComparer.OrdinalIgnoreCase);

    // The model of MyInvitations_SelfInvitation_DeclineThenAccept (JsonModels).
    public static IEnumerable<TestDataRow<SelfInvitationModel>> SelfInvitations()
        => JsonModels.Read<SelfInvitationModel>(typeof(MyInvitationTests), nameof(MyInvitations_SelfInvitation_DeclineThenAccept));

    // The model of MyInvitations_LandingSignedOut_ContinuesToSignIn (JsonModels).
    public static IEnumerable<TestDataRow<InvitationLinkModel>> InvitationLinks()
        => JsonModels.Read<InvitationLinkModel>(typeof(MyInvitationTests), nameof(MyInvitations_LandingSignedOut_ContinuesToSignIn));

    // ACC-MYI-01: A self-invitation is declined on Invitations, and a second one is accepted.
    // An Administrator or Owner invites the own e-mail to the project as Reader; the invitation landing of a signed-in
    // visitor opens /invitations, where Decline removes it (Declined on Members); a second one is accepted, opens the
    // project, and the own role stays above Reader. The id of the landing comes from the JSON model
    // (MyInvitationTests.json).
    [Test]
    [MethodDataSource(nameof(SelfInvitations))]
    [TestCase(104)]
    [UserRole(Role.Admin)]
    public async Task MyInvitations_SelfInvitation_DeclineThenAccept(SelfInvitationModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var key = $"{Routes.Organization}.{Routes.Project}";
        var mine = new MyInvitationsPage(App, Routes);
        var members = new MembersPage(App, Routes);

        await Step(1, "Open the Invitations page");
        await mine.OpenAsync();

        // The intro shows the e-mail as the sign-in has it; the API stores an invitation's e-mail in lower case, as the
        // invitations table lists it.
        var shown = await mine.SignedInEmailAsync();
        var email = shown.ToLowerInvariant();
        if (!Target.IsMock && await mine.Entry(key).CountAsync() > 0)
        {
            // A leftover of an aborted run on a deployed target.
            await members.OpenAsync();
            await members.Invitations.RevokePendingAsync(email);
            await mine.OpenAsync();
        }

        // A deployed target names the leased user; the mock's user (ada@example.com) is not a pool user.
        if (Target.IsMock)
        {
            await Expect(mine.Intro).ToHaveTextAsync($"Organizations and projects that invited {shown}.");
        }
        else
        {
            await Expect(mine.Intro).ToHaveTextAsync(new Regex($@"^Organizations and projects that invited {Regex.Escape(User.Email)}\.$", RegexOptions.IgnoreCase));
        }

        await Expect(mine.Entry(key)).ToHaveCountAsync(0);
        await Expect(mine.GoToMyOrganizationsLink).ToBeVisibleAsync();

        await Step(2, "Invite the own email to the project as \"Reader\"");

        // The API lists every invitation for good: on a deployed target, earlier runs left Declined and Accepted ones of
        // the own e-mail, so the test counts its own on top of them.
        await members.OpenAsync();
        await Expect(members.Invitations.Table).ToBeVisibleAsync();
        var declined = await members.Invitations.Row(email, "Declined").CountAsync();
        var accepted = await members.Invitations.Row(email, "Accepted").CountAsync();
        var name = await App.SignedInNameAsync();
        await InviteAsReaderAsync(members, email);

        await Step(3, "Open the invitation's landing");
        await App.GotoAsync(Routes.InvitationAccept(id: model.LandingId));
        await App.ExpectAtAsync(Routes.MyInvitations);
        await mine.WaitForListAsync();
        var entry = mine.Entry(key);
        await Expect(entry).ToHaveCountAsync(1);
        await Expect(entry.GetByText("Reader", new() { Exact = true })).ToBeVisibleAsync();

        // A deployed target names the token's user, or the account id; the relative expiry rounds.
        var inviter = Target.IsMock ? Regex.Escape(name) : @"\S.*";
        await Expect(mine.InvitedBy(entry)).ToHaveTextAsync(InvitedBy(inviter));
        await Expect(mine.AcceptButton(entry)).ToBeVisibleAsync();
        await Expect(mine.DeclineButton(entry)).ToBeVisibleAsync();

        await Step(4, "Click \"Decline\"");
        await mine.DeclineButton(entry).ClickAsync();
        await Expect(entry).ToHaveCountAsync(0);
        pendingSelfInvitations.Remove(email);

        await Step(5, "Open the project's Members page");
        await members.OpenAsync();
        await Expect(members.Invitations.Row(email, "Declined")).ToHaveCountAsync(declined + 1);
        await Step(6, "Invite the own email as \"Reader\" again");
        await InviteAsReaderAsync(members, email);

        await Step(7, "Open the Invitations page and click \"Accept\"");
        await mine.OpenAsync();
        await Expect(entry).ToHaveCountAsync(1);
        await mine.AcceptButton(entry).ClickAsync();
        await Expect(App.Toast($"You joined {key}")).ToBeVisibleAsync();
        pendingSelfInvitations.Remove(email);
        await App.ExpectAtAsync((Routes with { View = AppRoutes.DefaultView }).Annotations);

        await Step(8, "Open the project's Members page");
        await members.OpenAsync();
        await Expect(members.Members.OwnRoleSelect).ToHaveTextAsync(AdminRole());
        await Expect(members.Invitations.Row(email, "Declined")).ToHaveCountAsync(declined + 1);
        await Expect(members.Invitations.Row(email, "Accepted")).ToHaveCountAsync(accepted + 1);
    }

    // ACC-MYI-02: An invited user without an account joins through Invitations.
    // In the mock's invited scenario Ada Lovelace has no account and an invitation to acme.billing as Contributor, so
    // the app opens /invitations; Accept creates the account in the project, and /orgs lists it with that role. An
    // invitation accepts no agreements (424-279): the new account is asked once, over the project's page.
    [Test]
    [TestCase(106)]
    [NoInputModel("It only accepts the one invitation that the mock's invited scenario holds, and the agreements that the app then asks for.")]
    [MockOnly("the invited scenario, a user without an account who has a pending invitation")]
    public async Task MyInvitations_InvitedNewUser_JoinsProject()
    {
        var billing = AppRoutes.Parse("acme/billing");

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "invited");
        await Step(1, "Open the app as an invited new user");
        await app.GotoAsync(billing.Home);
        await app.ExpectAtAsync(billing.MyInvitations);
        var mine = new MyInvitationsPage(app, billing);
        await mine.WaitForListAsync();
        var entry = mine.Entry("acme.billing");
        await Expect(entry.GetByText("Contributor", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(mine.InvitedBy(entry)).ToHaveTextAsync(InvitedBy(Regex.Escape("Grace Hopper")));
        await Expect(mine.CreateOwnOrganizationLink).ToBeVisibleAsync();

        await Step(2, "Click \"Accept\"");
        await mine.AcceptButton(entry).ClickAsync();
        await Expect(app.Toast("You joined acme.billing")).ToBeVisibleAsync();
        await app.ExpectAtAsync(billing.Annotations);
        var agreements = new AgreementsDialog(app);
        await Expect(agreements.Root).ToHaveAccessibleNameAsync(AgreementsDialog.FirstTitle);

        // It can't be dismissed: no Close, and Escape leaves it open.
        await Expect(agreements.CloseButton).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(agreements.Root).ToBeVisibleAsync();

        await Step(3, "Click \"Accept and continue\"");
        await agreements.AcceptAsync();
        await app.WaitForReadyAsync();
        await Expect(app.UserMenu).ToHaveAccessibleNameAsync("User menu for Ada Lovelace");

        await Step(4, "Open the Organizations page");
        var organizations = new OrganizationsPage(app, billing);
        await organizations.OpenAsync();
        await Expect(organizations.Organization("acme")).ToBeVisibleAsync();
        await Expect(organizations.Project("acme", "billing")).ToHaveAccessibleNameAsync("billing Contributor");
    }

    // ACC-MYI-03: The invitation landing asks a signed-out visitor to continue to the sign-in.
    // Signed out, the landing of an invitation e-mail explains itself and Continue starts the sign-in with the
    // invitation: the mock signs in through /callback to /invitations, a deployed target leaves for AuthKit with the
    // invitation's token (where the test ends signed out; the runtime signs the user in again for the next test). The
    // mock's sign-in ignores the token; there a unit test of the admin UI checks it
    // (test/unit/access/invitation-landing.test.ts). The id and the token of the link come from the JSON model
    // (MyInvitationTests.json).
    [Test]
    [MethodDataSource(nameof(InvitationLinks))]
    [TestCase(107)]
    public async Task MyInvitations_LandingSignedOut_ContinuesToSignIn(InvitationLinkModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        await Step(1, "Open the Organizations page and sign out");
        await new OrganizationsPage(App, Routes).OpenAsync();
        await App.SignOutAsync();

        await Step(2, "Open the invitation's landing");
        var landing = new InvitationLandingPage(App, Routes);
        await landing.OpenAsync(id: model.Id, token: model.Token);
        await Expect(landing.Intro).ToBeVisibleAsync();
        await Expect(landing.ContinueButton).ToBeVisibleAsync();

        await Step(3, "Click \"Continue\"");
        if (!Target.IsMock)
        {
            // The hosted page may refuse the made-up token; the test only shows that the sign-in started with it.
            var token = await landing.ContinueToAuthKitAsync();
            await Verify($"the sign-in gives AuthKit the invitation token {model.Token}", async () => await Assert.That(token).IsEqualTo(model.Token));
            await Verify("the browser left the app's host", WaitForHostedPageAsync);
            return;
        }

        var navigations = RecordMainFrameNavigations();
        await landing.ContinueButton.ClickAsync();
        await App.ExpectAtAsync(Routes.MyInvitations);
        await Expect(new MyInvitationsPage(App, Routes).Heading).ToBeVisibleAsync();
        await ExpectSignedInThroughCallbackAsync(navigations);
    }

    // Revokes the self-invitation the test left pending: a pending one would block the next run's invitation.
    protected override async Task CleanUpAsync()
    {
        if (pendingSelfInvitations.Count > 0)
        {
            var members = new MembersPage(App, Routes);
            await members.OpenAsync();
            foreach (var email in pendingSelfInvitations)
            {
                await members.Invitations.RevokePendingAsync(email);
            }
        }

        await base.CleanUpAsync();
    }

    // Invites the e-mail with the role the dialog starts with, Reader.
    private async Task InviteAsReaderAsync(MembersPage members, string email)
    {
        var invite = members.Invite;
        await invite.OpenAsync();
        await Expect(invite.RoleSelect).ToHaveTextAsync("Reader");
        pendingSelfInvitations.Add(email);
        await invite.InviteAsync(email);
    }

    // "Invited by <inviter> · expires <relative time>", whatever the time and the template's line breaks around it;
    // inviter is a pattern.
    private static Regex InvitedBy(string inviter)
    {
        return new Regex($@"^\s*Invited by {inviter} · expires\s+\S[\s\S]*$");
    }

    // The own role of an Administrator or Owner, above the invitation's Reader.
    [GeneratedRegex("^(Administrator|Owner)$")]
    private static partial Regex AdminRole();
}
