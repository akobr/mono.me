using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// Members: the project Members page with its members table, the locked own role and the Owner-only controls, the
// roles legend and the highlight of a member, role changes and removal, no access below Administrator, and leaving a
// project from its Settings, which every member but the only Owner may.
[Area(Area.Access)]
public sealed partial class MemberTests : PlatformTest
{
    // The exhibition of the mock: the project exhibition/exhibition of Grace Hopper, with a small catalog, which any
    // user may join as a Reader.
    private static readonly AppRoutes Exhibition = AppRoutes.Parse("exhibition/exhibition");

    // The model of Members_OnlyOwner_CannotBeDemotedOrRemoved (JsonModels).
    public static IEnumerable<TestDataRow<DisposableProjectModel>> OwnedProjects()
        => JsonModels.Read<DisposableProjectModel>(typeof(MemberTests), nameof(Members_OnlyOwner_CannotBeDemotedOrRemoved));

    // The model of Members_ChangeRoleAndRemove_UpdatesTable (JsonModels).
    public static IEnumerable<TestDataRow<MemberChangesModel>> MemberChanges()
        => JsonModels.Read<MemberChangesModel>(typeof(MemberTests), nameof(Members_ChangeRoleAndRemove_UpdatesTable));

    // The model of Members_OnlyOwner_CannotLeave (JsonModels).
    public static IEnumerable<TestDataRow<DisposableProjectModel>> KeptProjects()
        => JsonModels.Read<DisposableProjectModel>(typeof(MemberTests), nameof(Members_OnlyOwner_CannotLeave));

    // ACC-MEM-01: The project Members page lists the members, locks the own role and highlights a member.
    // As an Administrator or Owner, the project's Members page has its sections, Roles and Invite; the own row ("you")
    // has the own account id and a locked role select; the legend describes the five roles; ?highlight=<account id>
    // marks exactly the own row.
    [Test]
    [TestCase(50)]
    [NoInputModel("It only opens the project's Members page and looks at the own row and the roles legend.")]
    [UserRole(Role.Admin)]
    public async Task Members_ProjectPage_LocksOwnRoleAndHighlights()
    {
        var members = new MembersPage(App, Routes);
        await Step(1, "Open the project's Members page");
        await members.OpenAsync();
        var name = await App.SignedInNameAsync();

        await Expect(members.InvitationsHeading).ToBeVisibleAsync();
        await Expect(members.Intro).ToBeVisibleAsync();
        await Expect(members.Legend.Button).ToBeVisibleAsync();
        await Expect(members.Invite.OpenButton).ToBeVisibleAsync();

        await Step(2, "Look at the members table");
        var table = members.Members;
        foreach (var column in new[] { "Name", "User", "Role" })
        {
            await Expect(table.ColumnHeader(column)).ToBeVisibleAsync();
        }

        await Expect(table.OwnRow).ToHaveCountAsync(1);
        var accountId = await table.OwnAccountIdAsync();
        await Expect(table.OwnRow.GetByText(accountId, new() { Exact = true })).ToBeVisibleAsync();

        await Step(3, "Look at the own role select");

        // A deployed target's account may have no name, and then the cell shows '–'.
        await Expect(table.OwnNameCell).ToContainTextAsync(Target.IsMock ? new Regex(Regex.Escape(name)) : new Regex($"{Regex.Escape(name)}|–"));
        await Expect(table.OwnRoleSelect).ToBeDisabledAsync();
        await Expect(table.OwnRoleSelect).ToHaveTextAsync(AdminRole());

        await Step(4, "Click \"Roles\"");
        await members.Legend.OpenAsync();
        await Expect(members.Legend.Roles).ToHaveTextAsync(RoleLegend.RoleLabels);
        await Expect(members.Legend.Descriptions).ToHaveTextAsync(RoleLegend.RoleDescriptions);
        await Expect(members.Legend.Root.GetByText("Manages members, invitations, shared certificates, the machine policy and views.", new() { Exact = true })).ToBeVisibleAsync();
        await Step(5, "Press Escape");
        await members.Legend.CloseAsync();

        await Step(6, "Open the Members page highlighting the own account");
        await members.OpenAsync(highlight: accountId);
        await Expect(table.OwnRow).ToHaveAttributeAsync("aria-current", "true");
        await Expect(table.HighlightedRows).ToHaveCountAsync(1);
    }

    // ACC-MEM-02: The only Owner of a new project can be neither demoted nor removed.
    // The creator of a new project is its only member and Owner: the last-Owner rule locks both the role select and
    // Remove of the own row, and the project has no invitations. The project's name comes from the JSON model
    // (MemberTests.json).
    [Test]
    [MethodDataSource(nameof(OwnedProjects))]
    [TestCase(52)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Members_OnlyOwner_CannotBeDemotedOrRemoved(DisposableProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);

        await Step(2, "Open the project's Members page");
        var members = new MembersPage(App, project);
        await members.OpenAsync();
        var table = members.Members;
        await Expect(table.Rows).ToHaveCountAsync(1);
        await Expect(table.OwnRow).ToHaveCountAsync(1);
        await Step(3, "Look at the own role select");
        await Expect(table.OwnRoleSelect).ToHaveTextAsync("Owner");
        await Expect(table.OwnRoleSelect).ToBeDisabledAsync();
        await Step(4, "Look at the own \"Remove\" button");
        await Expect(table.OwnRemoveButton).ToBeDisabledAsync();
        await Step(5, "Look at the Invitations section");
        await Expect(members.Invitations.NoInvitations).ToBeVisibleAsync();
    }

    // ACC-MEM-03: An Owner changes the role of a member and removes another member.
    // In the mock's acme/billing an Owner makes Grace Hopper an Administrator, which a reload keeps, and removes Alan
    // Turing after cancelling the first confirmation. The project, the members and the new role come from the JSON model
    // (MemberTests.json).
    [Test]
    [MethodDataSource(nameof(MemberChanges))]
    [TestCase(54)]
    [UserRole(Role.Owner)]
    [MockOnly("the seeded members Grace Hopper and Alan Turing of acme/billing")]
    public async Task Members_ChangeRoleAndRemove_UpdatesTable(MemberChangesModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var billing = AppRoutes.Parse(model.Project);
        var members = new MembersPage(App, billing);
        await Step(1, "Open the Members page of acme/billing");
        await members.OpenAsync();
        var table = members.Members;
        await Expect(table.Rows).ToHaveTextAsync([new Regex("Ada Lovelace"), new Regex("Alan Turing"), new Regex("Grace Hopper")]);
        await Expect(table.RoleSelect(model.Member)).ToHaveTextAsync("Contributor");
        await Expect(table.RoleSelect(model.Removed)).ToHaveTextAsync("Reader");

        await Step(2, "Open \"Role of Grace Hopper\"");
        await table.RoleSelect(model.Member).ClickAsync();
        await Expect(table.RoleOptions).ToHaveTextAsync(["Reader", "Contributor", "ContributorWithSecrets", "Administrator", "Owner"]);
        await Step(3, "Pick \"Administrator\"");
        await table.RoleOption(model.Role).ClickAsync();
        await Expect(App.Toast($"{model.Member} is now {model.Role}")).ToBeVisibleAsync();
        await Expect(table.RoleSelect(model.Member)).ToHaveTextAsync(model.Role);

        await Step(4, "Reload the page");

        // The same tab keeps its mock data; a new scenario would reset it.
        await members.OpenAsync();
        await Expect(table.RoleSelect(model.Member)).ToHaveTextAsync(model.Role);

        await Step(5, "Click \"Remove Alan Turing\"");
        var remove = table.RemoveDialog(model.Removed);
        await table.RemoveButton(model.Removed).ClickAsync();
        await remove.ExpectOpenAsync();
        await Expect(remove.Root).ToHaveAccessibleDescriptionAsync($"They lose their Reader role on {billing.Organization}.{billing.Project}.");
        await Step(6, "Click \"Cancel\"");
        await remove.CancelAsync();
        await Expect(table.Row(model.Removed)).ToHaveCountAsync(1);

        await Step(7, "Click \"Remove Alan Turing\", then \"Remove\" in the dialog");
        await table.RemoveButton(model.Removed).ClickAsync();
        await remove.ConfirmAsync("Remove");
        await Expect(App.Toast($"{model.Removed} removed")).ToBeVisibleAsync();
        await Expect(table.Row(model.Removed)).ToHaveCountAsync(0);
    }

    // ACC-MEM-04: Below Administrator the Members page offers no Invite and no access.
    // Exactly a Contributor of the project (Target:RoleProjects) reaches the Members page, but both sections say "No
    // access" with Retry, there is no Invite, and the roles legend still opens.
    [Test]
    [TestCase(55)]
    [NoInputModel("It only opens the Members page as a Contributor and looks at its No access states and the roles legend.")]
    [UserRole(Role.Contributor)]
    public async Task Members_Contributor_ShowsNoAccess()
    {
        var members = new MembersPage(App, Routes);
        await Step(1, "Open the project's Members page");
        await members.OpenAsync();
        await Expect(members.InvitationsHeading).ToBeVisibleAsync();
        await Expect(members.Legend.Button).ToBeVisibleAsync();

        await Step(2, "Look at the \"Project members\" section");
        await Expect(members.Members.NoAccess).ToBeVisibleAsync();
        await Expect(members.Members.RetryButton).ToBeVisibleAsync();
        await Step(3, "Look at the \"Invitations\" section");
        await Expect(members.Invitations.NoAccess).ToBeVisibleAsync();
        await Expect(members.Invitations.RetryButton).ToBeVisibleAsync();

        // Asserted once the page settled with its "No access" states.
        await Expect(members.Invite.OpenButton).ToHaveCountAsync(0);

        await Step(4, "Click \"Roles\"");
        await members.Legend.OpenAsync();
        await Expect(members.Legend.Roles).ToHaveTextAsync(RoleLegend.RoleLabels);
    }

    // ACC-MEM-05: A Contributor leaves a project from its Settings and loses access to it.
    // Exactly a Contributor of the project (Target:RoleProjects; the mock's acme/shipping) finds "Leave project" in the
    // footer of the Project card. Its confirmation names the role that goes and that only a new invitation brings it
    // back; Cancel keeps the membership. A confirmed leave opens /orgs with a toast, the organization's card lists the
    // project no more, and its address shows "You have no access here". Mock only: a leave drops the pool user's
    // membership for good on a deployed target.
    [Test]
    [TestCase(512)]
    [NoInputModel("It only leaves the acting role's project from its Settings and opens the project again.")]
    [UserRole(Role.Contributor)]
    [MockOnly("leaving drops the pool user's membership of the project for good on a deployed target")]
    public async Task Members_ContributorLeavesProject_LosesAccess()
    {
        var key = $"{Routes.Organization}.{Routes.Project}";
        var settings = new ProjectSettingsPage(App, Routes);
        await Step(1, "Open the project's Settings");
        await settings.OpenAsync();
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Contributor");
        await Expect(settings.LeaveProjectText).ToBeVisibleAsync();
        await Expect(settings.LeaveProjectButton).ToBeEnabledAsync();

        await Step(2, "Click \"Leave project\"");
        var leave = await settings.OpenLeaveDialogAsync();
        await Expect(leave.Root).ToHaveAccessibleDescriptionAsync($"You lose your Contributor role on {key}. To come back, you need a new invitation.");
        await Step(3, "Click \"Cancel\"");
        await leave.CancelAsync();
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Contributor");

        await Step(4, "Click \"Leave project\", then \"Leave project\" in the dialog");
        await settings.OpenLeaveDialogAsync();
        await settings.ConfirmLeaveAsync();
        await Expect(App.Toast($"You left {key}")).ToBeVisibleAsync();

        // The organization stays, with the user's other roles (the mock: Owner of acme and of acme/billing); no link of
        // the page, the navigation's included, leads into the project.
        var organizations = new OrganizationsPage(App, Routes);
        await Expect(organizations.Organization(Routes.Organization)).ToBeVisibleAsync();
        await Expect(organizations.LinksInto(Routes.Organization, Routes.Project)).ToHaveCountAsync(0);

        await Step(5, "Open the project's annotations");
        await App.GotoAsync(Routes.Annotations);
        await App.WaitForReadyAsync();
        await Expect(App.NoAccessHeading).ToBeVisibleAsync();
    }

    // ACC-MEM-06: A visitor leaves the exhibition from its Settings, and the Organizations page offers it again.
    // In the mock's default scenario the user joins the exhibition on /orgs and leaves it again on its Settings as a
    // Reader. The confirmation says that the exhibition can be joined again from Organizations; the leave opens /orgs
    // with a toast, without the exhibition's organization and with the offer of the exhibition back.
    [Test]
    [TestCase(513)]
    [NoInputModel("It only joins the exhibition from Organizations and leaves it again from its Settings.")]
    [MockOnly("the exhibition of the mock, which the default scenario's user is no member of")]
    public async Task Members_VisitorLeavesExhibition_OffersItAgain()
    {
        var key = $"{Exhibition.Organization}.{Exhibition.Project}";
        var organizations = new OrganizationsPage(App, Routes);
        await Step(1, "Open the Organizations page and click \"Join the exhibition\"");
        await organizations.OpenAsync();
        await organizations.JoinExhibitionAsync();
        await App.ExpectAtAsync(Exhibition.Annotations);

        await Step(2, "Open the exhibition's Settings");
        var settings = new ProjectSettingsPage(App, Exhibition);
        await settings.OpenAsync();
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Reader");
        await Expect(settings.LeaveProjectButton).ToBeEnabledAsync();
        await Step(3, "Click \"Leave project\"");
        var leave = await settings.OpenLeaveDialogAsync();
        await Expect(leave.Root).ToHaveAccessibleDescriptionAsync($"You lose your Reader role on {key}. You can join the exhibition again from Organizations.");

        await Step(4, "Click \"Leave project\" in the dialog");
        await settings.ConfirmLeaveAsync();
        await Expect(App.Toast($"You left {key}")).ToBeVisibleAsync();
        await Expect(organizations.Organization(Exhibition.Organization)).ToHaveCountAsync(0);
        await Expect(organizations.JoinExhibitionButton).ToBeVisibleAsync();
    }

    // ACC-MEM-07: The only Owner of a project cannot leave it.
    // The creator of a new project is its only member and Owner: the footer of the Project card on its Settings has a
    // disabled "Leave project" and says that another member must become an Owner first. The project's name comes from the
    // JSON model (MemberTests.json).
    [Test]
    [MethodDataSource(nameof(KeptProjects))]
    [TestCase(514)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Members_OnlyOwner_CannotLeave(DisposableProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);

        await Step(2, "Open the project's Settings");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Owner");

        await Step(3, "Look at the footer of the Project card");

        // The rule needs the project's members, which the page reads after it showed: the text comes with them.
        await Expect(settings.OnlyOwnerText).ToBeVisibleAsync();
        await Expect(settings.LeaveProjectButton).ToBeDisabledAsync();
        await Expect(settings.LeaveProjectText).ToHaveCountAsync(0);
    }

    // The own role of an Administrator or Owner.
    [GeneratedRegex("^(Administrator|Owner)$")]
    private static partial Regex AdminRole();
}
