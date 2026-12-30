using System.Globalization;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// Invitations: the Invite dialog of the project and of the organization (typed and pasted lists, one role and expiry,
// validation, already pending addresses) and the Invitations table's Resend, Copy link and Revoke. Every address is a
// generated sub-address of Target:EmailDomain; what a test leaves pending, its cleanup revokes (invitations cannot be
// deleted, so they stay listed as Revoked).
[Area(Area.Access)]
public sealed partial class InvitationTests : PlatformTest
{
    // The addresses a test invited to the project and to the organization, revoked in CleanUpAsync while pending.
    private readonly List<string> projectInvitations = [];
    private readonly List<string> organizationInvitations = [];

    // …/access/points/<key>/invitations of the project: the end of the path whose POST creates one invitation.
    private string InvitationsPath => $"/access/points/{Routes.Organization}.{Routes.Project}/invitations";

    // The model of Invitations_InviteResendRevoke_EndsRevoked (JsonModels).
    public static IEnumerable<TestDataRow<InvitationModel>> SingleInvitations()
        => JsonModels.Read<InvitationModel>(typeof(InvitationTests), nameof(Invitations_InviteResendRevoke_EndsRevoked));

    // The model of Invitations_TypedList_SendsOneRoleAndExpiry (JsonModels).
    public static IEnumerable<TestDataRow<TypedInvitationsModel>> TypedInvitations()
        => JsonModels.Read<TypedInvitationsModel>(typeof(InvitationTests), nameof(Invitations_TypedList_SendsOneRoleAndExpiry));

    // The model of Invitations_PastedListToOrganization_SendsEach (JsonModels).
    public static IEnumerable<TestDataRow<PastedInvitationsModel>> PastedInvitations()
        => JsonModels.Read<PastedInvitationsModel>(typeof(InvitationTests), nameof(Invitations_PastedListToOrganization_SendsEach));

    // The model of Invitations_InvalidAndPendingAddresses_AreRefused (JsonModels).
    public static IEnumerable<TestDataRow<RefusedInvitationsModel>> RefusedInvitations()
        => JsonModels.Read<RefusedInvitationsModel>(typeof(InvitationTests), nameof(Invitations_InvalidAndPendingAddresses_AreRefused));

    // ACC-INV-01: Invite one person, resend and copy the link, then revoke the invitation.
    // One typed address gets a Pending Reader invitation from the signed-in user; Resend keeps it pending, Copy link
    // copies its landing link, a cancelled Revoke changes nothing, and Revoke leaves it Revoked without actions. The address
    // comes from the JSON model (InvitationTests.json).
    [Test]
    [MethodDataSource(nameof(SingleInvitations))]
    [TestCase(77)]
    [UserRole(Role.Admin)]
    public async Task Invitations_InviteResendRevoke_EndsRevoked(InvitationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("email", PlatformData.Email());
        var model = Fill(declared);
        var email = model.Email;
        await InstallClipboardRecorderAsync();
        await InstallRequestRecorderAsync();

        var members = new MembersPage(App, Routes);
        await Step(1, "Open the project's Members page and click \"Invite\"");
        await members.OpenAsync();
        var name = await App.SignedInNameAsync();

        var invite = members.Invite;
        await invite.OpenAsync();
        await Expect(invite.Root).ToHaveAccessibleDescriptionAsync($"To {Routes.Organization}.{Routes.Project}. Everyone gets the same role and expiry.");
        await Expect(invite.RoleSelect).ToHaveTextAsync("Reader");
        await Expect(invite.ExpiresField).ToHaveValueAsync("7");

        await Step(2, "Type the email and press Enter");
        projectInvitations.Add(email);
        await invite.AddEmailAsync(email);

        await Step(3, "Click \"Send invitations\"");
        await invite.SendAsync();
        await Expect(App.Toast(InviteDialog.SentToast(1))).ToBeVisibleAsync();
        await Expect(invite.Root).ToBeHiddenAsync();

        await Step(4, "Find the email's row in the Invitations section");
        var invitations = members.Invitations;
        var row = invitations.Row(email);
        await Expect(row).ToHaveCountAsync(1);
        await Expect(invitations.Cell(row, "Role")).ToHaveTextAsync("Reader");
        await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Pending");

        // A deployed target names the token's user, or the account id.
        await Expect(invitations.Cell(row, "Invited by")).ToHaveTextAsync(Target.IsMock ? new Regex($"^{Regex.Escape(name)}$") : NotBlank());
        foreach (var action in new[] { "Copy link", "Resend", "Revoke" })
        {
            await Expect(invitations.Action(row, action)).ToBeVisibleAsync();
        }

        await Step(5, "Click \"Resend\" in the row");
        await invitations.Action(row, "Resend").ClickAsync();
        await Expect(App.Toast("Invitation resent")).ToBeVisibleAsync();
        await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Pending");

        await Step(6, "Click \"Copy link\" in the row");
        var id = await ResentInvitationIdAsync();
        await invitations.Action(row, "Copy link").ClickAsync();
        await Expect(App.Toast("Invitation link copied")).ToBeVisibleAsync();
        var origin = new Uri(Page.Url).GetLeftPart(UriPartial.Authority);
        await WaitForCopiedTextAsync($"{origin}/invitations/accept?id={Uri.EscapeDataString(id)}");

        await Step(7, "Click \"Revoke\" in the row, then \"Cancel\"");
        var revoke = invitations.RevokeDialog(email);
        await invitations.Action(row, "Revoke").ClickAsync();
        await revoke.ExpectOpenAsync();
        await Expect(revoke.Root).ToHaveAccessibleDescriptionAsync("The invitation link stops working.");
        await revoke.CancelAsync();
        await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Pending");

        await Step(8, "Click \"Revoke\", then \"Revoke\" in the dialog");
        await invitations.Action(row, "Revoke").ClickAsync();
        await revoke.ConfirmAsync("Revoke");
        await Expect(App.Toast("Invitation revoked")).ToBeVisibleAsync();
        await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Revoked");
        projectInvitations.Remove(email);
        foreach (var action in new[] { "Copy link", "Resend", "Revoke" })
        {
            await Expect(invitations.Action(row, action)).ToHaveCountAsync(0);
        }
    }

    // ACC-INV-02: Several typed addresses get one invitation each, with one role and expiry.
    // A typed space or comma commits the address before it (in lower case), and Send commits the rest; an Owner picks
    // Contributor among the five roles and 14 days, and every address gets a Pending Contributor invitation with them. The
    // addresses, the typed text, the role and the days come from the JSON model (InvitationTests.json).
    [Test]
    [MethodDataSource(nameof(TypedInvitations))]
    [TestCase(79)]
    [UserRole(Role.Owner)]
    public async Task Invitations_TypedList_SendsOneRoleAndExpiry(TypedInvitationsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var first = Placeholders.Set("a", PlatformData.Email());
        Placeholders.Set("b", PlatformData.Email());
        Placeholders.Set("c", PlatformData.Email());
        Placeholders.Set("a-upper", first.ToUpperInvariant());
        var model = Fill(declared);
        var emails = model.Emails;
        var days = model.ExpiresInDays.ToString(CultureInfo.InvariantCulture);
        await InstallRequestRecorderAsync();

        var members = new MembersPage(App, Routes);
        await Step(1, "Open the project's Members page and click \"Invite\"");
        await members.OpenAsync();
        var invite = members.Invite;
        await invite.OpenAsync();

        await Step(2, "Type three addresses key by key");
        await invite.EmailsInput.PressSequentiallyAsync(model.Typed);

        // The last address has no separator behind it, so it is still text.
        await Expect(invite.Tags).ToHaveCountAsync(emails.Length - 1);
        await Expect(invite.Tag(emails[0])).ToBeVisibleAsync();
        await Expect(invite.Tag(emails[1])).ToBeVisibleAsync();
        await Expect(invite.EmailsInput).ToHaveValueAsync(emails[^1]);

        await Step(3, "Open \"Role\"");
        await invite.RoleSelect.ClickAsync();
        await Expect(invite.RoleOptions).ToHaveTextAsync(["Reader", "Contributor", "ContributorWithSecrets", "Administrator", "Owner"]);
        await Step(4, "Pick \"Contributor\" and set \"Expires after (days)\" to 14");
        await invite.SelectRoleAsync(model.Role);
        await invite.ExpiresField.FillAsync(days);
        await Expect(invite.ExpiresField).ToHaveValueAsync(days);
        await Expect(invite.EmailsInput).ToHaveValueAsync(emails[^1]);

        await Step(5, "Click \"Send invitations\"");
        projectInvitations.AddRange(emails);
        await invite.SendAsync();
        await Expect(App.Toast(InviteDialog.SentToast(emails.Length))).ToBeVisibleAsync();
        await Expect(invite.Root).ToBeHiddenAsync();

        // The relative expiry of the table rounds; the requests show the one expiry each got.
        await Verify($"the page sent {emails.Length} invitations, each with the role {model.Role} and {days} days", async () =>
        {
            var sent = (await RecordedRequestsAsync())
                .Where(request => request.Method == "POST" && request.Path.EndsWith(InvitationsPath, StringComparison.Ordinal))
                .ToList();
            await Assert.That(sent.Count).IsEqualTo(emails.Length);
            foreach (var request in sent)
            {
                await Assert.That(request.Body ?? string.Empty).Matches(SentWith(model.Role, model.ExpiresInDays));
            }
        });

        await Step(6, "Find the rows of the three addresses in the Invitations section");
        var invitations = members.Invitations;
        foreach (var email in emails)
        {
            var row = invitations.Row(email);
            await Expect(row).ToHaveCountAsync(1);
            await Expect(invitations.Cell(row, "Role")).ToHaveTextAsync(model.Role);
            await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Pending");
        }
    }

    // ACC-INV-03: A list pasted from a mail client invites people to the organization.
    // On the organization's Members page an Owner of the organization pastes a list with display names, a quoted name
    // with a comma and a repeated address: it becomes exactly the two bare addresses, each invited as Reader. The addresses
    // and the pasted text come from the JSON model (InvitationTests.json).
    [Test]
    [MethodDataSource(nameof(PastedInvitations))]
    [TestCase(80)]
    [UserRole(Role.Owner)]
    public async Task Invitations_PastedListToOrganization_SendsEach(PastedInvitationsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("a", PlatformData.Email());
        Placeholders.Set("b", PlatformData.Email());
        var model = Fill(declared);
        var emails = model.Emails;

        var members = new OrganizationMembersPage(App, Routes);
        await Step(1, "Open the organization's Members page");
        await members.OpenAsync();
        await Expect(members.Intro).ToBeVisibleAsync();
        await Expect(members.Members.OwnRow).ToHaveCountAsync(1);
        await Expect(members.InvitationsHeading).ToBeVisibleAsync();

        await Step(2, "Click \"Invite\"");
        var invite = members.Invite;
        await invite.OpenAsync();
        await Expect(invite.Root).ToHaveAccessibleDescriptionAsync($"To {Routes.Organization}. Everyone gets the same role and expiry.");

        await Step(3, "Paste a list of addresses with display names");
        await invite.PasteAsync(model.Pasted);
        await Expect(invite.Tags).ToHaveCountAsync(emails.Length);
        await Expect(invite.Tag(emails[0])).ToBeVisibleAsync();
        await Expect(invite.Tag(emails[1])).ToBeVisibleAsync();

        await Step(4, "Click \"Send invitations\"");
        organizationInvitations.AddRange(emails);
        await invite.SendAsync();
        await Expect(App.Toast(InviteDialog.SentToast(emails.Length))).ToBeVisibleAsync();
        await Expect(invite.Root).ToBeHiddenAsync();

        await Step(5, "Find the rows of both addresses in the Invitations section");
        var invitations = members.Invitations;
        foreach (var email in emails)
        {
            var row = invitations.Row(email);
            await Expect(row).ToHaveCountAsync(1);
            await Expect(invitations.Cell(row, "Role")).ToHaveTextAsync("Reader");
            await Expect(invitations.Cell(row, "Status")).ToHaveTextAsync("Pending");
        }
    }

    // ACC-INV-04: Missing, invalid and already invited addresses are refused.
    // Send with nothing typed asks for an address, an invalid tag is struck through and disables Send, and reopening
    // clears both; an address with a pending invitation is refused and stays as the only tag while the other is sent. The
    // three texts come from the JSON model (InvitationTests.json).
    [Test]
    [MethodDataSource(nameof(RefusedInvitations))]
    [TestCase(82)]
    [UserRole(Role.Admin)]
    public async Task Invitations_InvalidAndPendingAddresses_AreRefused(RefusedInvitationsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("a", PlatformData.Email());
        Placeholders.Set("b", PlatformData.Email());
        var model = Fill(declared);
        var (first, second) = (model.Pending, model.Other);

        var members = new MembersPage(App, Routes);
        await Step(1, "Open the Members page, click \"Invite\", then \"Send invitations\" with an empty field");
        await members.OpenAsync();
        var invite = members.Invite;
        await invite.OpenAsync();

        await invite.SendButton.ClickAsync();
        await Expect(invite.EmailsError).ToHaveTextAsync("Enter at least one email address.");
        await Expect(invite.EmailsInput).ToBeFocusedAsync();
        await Expect(invite.Root).ToBeVisibleAsync();

        await Step(2, "Type an invalid address");
        await invite.EmailsInput.PressSequentiallyAsync($"{model.Invalid} ");
        await Expect(invite.Tag(model.Invalid)).ToBeVisibleAsync();
        await Expect(invite.TagText(model.Invalid)).ToHaveCSSAsync("text-decoration-line", "line-through");
        await Expect(invite.EmailsError).ToHaveTextAsync($"Not an email: {model.Invalid}");
        await Expect(invite.SendButton).ToBeDisabledAsync();

        await Step(3, "Click \"Cancel\", then \"Invite\" again");
        await invite.CancelButton.ClickAsync();
        await Expect(invite.Root).ToBeHiddenAsync();
        await invite.OpenAsync();
        await Expect(invite.Tags).ToHaveCountAsync(0);
        await Expect(invite.EmailsError).ToHaveCountAsync(0);

        await Step(4, "Invite the first address");
        projectInvitations.AddRange([first, second]);
        await invite.InviteAsync(first);

        await Step(5, "Click \"Invite\", add both addresses and click \"Send invitations\"");

        // The same title follows: wait for the first toast to close.
        await App.ExpectToastsGoneAsync();
        await invite.OpenAsync();
        await invite.AddEmailAsync(first);
        await invite.AddEmailAsync(second);
        await invite.SendAsync();
        await Expect(App.Toast("1 invitation sent")).ToBeVisibleAsync();
        await Expect(invite.Failures).ToHaveTextAsync($"{first}: A pending invitation already exists.");
        await Expect(invite.Tags).ToHaveCountAsync(1);
        await Expect(invite.Tag(first)).ToBeVisibleAsync();

        await Step(6, "Click \"Cancel\"");
        await invite.CancelButton.ClickAsync();
        await Expect(invite.Root).ToBeHiddenAsync();
        var invitations = members.Invitations;
        foreach (var email in new[] { first, second })
        {
            await Expect(invitations.Row(email)).ToHaveCountAsync(1);
            await Expect(invitations.Cell(invitations.Row(email), "Status")).ToHaveTextAsync("Pending");
        }

        await Expect(invitations.Row(model.Invalid)).ToHaveCountAsync(0);
    }

    // Revokes what the test left pending: invitations cannot be deleted, and a pending one would block an invitation of
    // the same address.
    protected override async Task CleanUpAsync()
    {
        if (projectInvitations.Count > 0)
        {
            var members = new MembersPage(App, Routes);
            await members.OpenAsync();
            foreach (var email in projectInvitations)
            {
                await members.Invitations.RevokePendingAsync(email);
            }
        }

        if (organizationInvitations.Count > 0)
        {
            var members = new OrganizationMembersPage(App, Routes);
            await members.OpenAsync();
            foreach (var email in organizationInvitations)
            {
                await members.Invitations.RevokePendingAsync(email);
            }
        }

        await base.CleanUpAsync();
    }

    // The body of an invitation's request with the role and the days until it expires, in any order.
    private static Regex SentWith(string role, int days)
    {
        return new Regex($@"(?=.*""Role"":\s*""{Regex.Escape(role)}"")(?=.*""ExpiresInDays"":\s*{days}\b)", RegexOptions.Singleline);
    }

    // The id of the invitation that the test sent again, from the one request of Resend (POST …/invitations/<id>/resend):
    // the page shows no id.
    private async Task<string> ResentInvitationIdAsync()
    {
        var resend = new Regex($"{Regex.Escape(InvitationsPath)}/([^/]+)/resend$");
        var ids = (await RecordedRequestsAsync())
            .Where(request => request.Method == "POST")
            .Select(request => resend.Match(request.Path))
            .Where(match => match.Success)
            .Select(match => Uri.UnescapeDataString(match.Groups[1].Value))
            .ToList();
        await Assert.That(ids).HasSingleItem().Because("the test sent one invitation again");
        return ids[0];
    }

    [GeneratedRegex(@"\S")]
    private static partial Regex NotBlank();
}
