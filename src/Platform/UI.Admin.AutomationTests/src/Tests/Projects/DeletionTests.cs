using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// Delete and Restore (424-390): deleting organizations, projects and views with a restore window. The Danger zone of a
// project's Settings (Owners of the project or of its organization) with the typed confirmation and Undo of the toast;
// the organization's settings (Organization settings in the navigation, Owners only) with Recently deleted (Restore,
// Delete now) and Delete organization; Recently deleted organizations on /orgs; Delete, Show deleted and Restore on a
// project's Views; and the page of a deleted organization, project or view that a deep link opens. A project is deleted
// only in a disposable project and an organization only in a disposable organization; a delete, a restore and a purge
// need a recent sign-in, so on a deployed target each test signs in afresh first (SignInRecentlyAsync), and its
// cleanup deletes and purges its target. The API purges within minutes of a purge request, the mock at once.
[Area(Area.Projects)]
public sealed partial class DeletionTests : PlatformTest
{
    // How long Delete now may take on a deployed target: the purge starts at the earliest two minutes after the delete,
    // the worker runs every minute, and an empty project is purged in one run.
    private static readonly TimeSpan PurgeTimeout = TimeSpan.FromMinutes(6);

    // The model of Deletion_ProjectFromDangerZone_UndoRestoresIt (JsonModels).
    public static IEnumerable<TestDataRow<DeletedProjectModel>> UndoneProjects()
        => JsonModels.Read<DeletedProjectModel>(typeof(DeletionTests), nameof(Deletion_ProjectFromDangerZone_UndoRestoresIt));

    // The model of Deletion_ProjectRestoredFromRecentlyDeleted_ReopensIt (JsonModels).
    public static IEnumerable<TestDataRow<DeletedProjectModel>> RestoredProjects()
        => JsonModels.Read<DeletedProjectModel>(typeof(DeletionTests), nameof(Deletion_ProjectRestoredFromRecentlyDeleted_ReopensIt));

    // The model of Deletion_DeleteNow_PurgesTheProject (JsonModels).
    public static IEnumerable<TestDataRow<DeletedProjectModel>> PurgedProjects()
        => JsonModels.Read<DeletedProjectModel>(typeof(DeletionTests), nameof(Deletion_DeleteNow_PurgesTheProject));

    // The model of Deletion_Organization_RestoredOnOrganizations (JsonModels).
    public static IEnumerable<TestDataRow<DeletedOrganizationModel>> DeletedOrganizations()
        => JsonModels.Read<DeletedOrganizationModel>(typeof(DeletionTests), nameof(Deletion_Organization_RestoredOnOrganizations));

    // The model of Deletion_View_ShowDeletedRestoresIt (JsonModels).
    public static IEnumerable<TestDataRow<DeletedViewModel>> DeletedViews()
        => JsonModels.Read<DeletedViewModel>(typeof(DeletionTests), nameof(Deletion_View_ShowDeletedRestoresIt));

    // The model of Deletion_DeepLinkToDeletedProject_RestoreReopensIt (JsonModels).
    public static IEnumerable<TestDataRow<DeletedProjectModel>> LinkedProjects()
        => JsonModels.Read<DeletedProjectModel>(typeof(DeletionTests), nameof(Deletion_DeepLinkToDeletedProject_RestoreReopensIt));

    // ORG-DEL-01: An Owner deletes a project from its Danger zone, and Undo of the toast restores it.
    // The Danger zone is the last section of a project's Settings for its Owner. Delete project shows what goes and asks
    // for the key; a wrong key keeps the button disabled, and Cancel deletes nothing. The delete opens the organization's
    // overview without the project's card, and Undo of the toast restores it with its Settings. The project comes from
    // the JSON model (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(UndoneProjects))]
    [TestCase(535)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Deletion_ProjectFromDangerZone_UndoRestoresIt(DeletedProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);
        var key = KeyOf(project);
        var settings = new ProjectSettingsPage(App, project);
        await InstallRequestRecorderAsync();

        await Step(2, "Open the project's Settings at the Danger zone");
        await settings.OpenAsync("danger-zone");
        await Expect(settings.DangerZoneHeading).ToBeVisibleAsync();
        await Expect(settings.DangerZoneDescription).ToBeVisibleAsync();
        await Expect(settings.DeleteProjectButton).ToBeVisibleAsync();
        await Verify("the Danger zone is the last section of the page", async () =>
            await Assert.That(await settings.DangerZone.EvaluateAsync<bool>("section => section.nextElementSibling === null")).IsTrue()
                .Because("the Danger zone is the last section of the page"));

        await Step(3, "Click \"Delete project\"");
        var dialog = await settings.OpenDeleteProjectAsync();
        await Expect(dialog.Description).ToHaveTextAsync(ProjectSettingsPage.DeleteProjectDescription);
        await Expect(dialog.CountsHeading).ToBeVisibleAsync();
        await Expect(dialog.Count("0 annotations")).ToBeVisibleAsync();
        await Expect(dialog.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {key} to confirm");
        await Expect(dialog.ConfirmationInput).ToHaveAttributeAsync("placeholder", key);
        await Expect(dialog.ConfirmButton(ProjectSettingsPage.DeleteProjectLabel)).ToBeDisabledAsync();

        await Step(4, "Type the key without its last character, then click \"Cancel\"");
        await dialog.Dialog.TypeConfirmationAsync(key[..^1]);
        await Expect(dialog.ConfirmButton(ProjectSettingsPage.DeleteProjectLabel)).ToBeDisabledAsync();
        await dialog.Dialog.CancelAsync();
        await App.ExpectAtAsync(project.Settings());
        await Verify("no DELETE request was sent", async () =>
            await Assert.That((await RecordedRequestsAsync()).Where(request => request.Method == "DELETE").Select(request => request.Path)).IsEmpty()
                .Because("Cancel deletes nothing"));

        await Step(5, "Delete the project with its key typed");
        await settings.DeleteProjectAsync();
        await App.ExpectAtAsync(project.OrganizationOverview);
        var deleted = $"Project {key} deleted";
        await Expect(App.Toast(deleted)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(deleted)).ToHaveTextAsync(RestorableUntil("Restorable in the organization's settings"));
        await Expect(App.ToastAction(deleted, "Undo")).ToBeVisibleAsync();
        var overview = new OrganizationOverview(App, project);
        await Expect(overview.Heading).ToBeVisibleAsync();
        await Expect(overview.ProjectLink(project.Project)).ToHaveCountAsync(0);

        await Step(6, "Click \"Undo\" in the toast");
        await App.ToastAction(deleted, "Undo").ClickAsync();
        await Expect(App.Toast($"Project {key} restored")).ToBeVisibleAsync();
        await Expect(overview.ProjectLink(project.Project)).ToBeVisibleAsync();

        await Step(7, "Open the project's Settings");
        await settings.OpenAsync();
        await Expect(settings.ProjectValue("Your role")).ToHaveTextAsync("Owner");
        await Expect(settings.DeleteProjectButton).ToBeVisibleAsync();
    }

    // ORG-DEL-02: A deleted project is listed in the organization's Recently deleted and restored from there.
    // Organization settings, in the navigation of an Owner of the organization, lists the deleted project with who
    // deleted it and the day its purge starts; Restore takes it off the list and brings its card and its page back. The
    // project comes from the JSON model (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(RestoredProjects))]
    [TestCase(536)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Deletion_ProjectRestoredFromRecentlyDeleted_ReopensIt(DeletedProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);
        var key = KeyOf(project);

        await Step(2, "Delete the project from its Danger zone");
        await DeleteFromDangerZoneAsync(project);

        await Step(3, "Open \"Organization settings\" in the navigation");
        await App.NavigateAsync("Organization settings");
        await App.ExpectAtAsync(project.OrganizationSettings);
        var organization = new OrganizationSettingsPage(App, project);
        await Expect(organization.DeletedItem(key)).ToBeVisibleAsync();
        await Expect(organization.DeletedItemBadge(key, "project")).ToBeVisibleAsync();
        await Expect(organization.DeletedItem(key)).ToContainTextAsync(DeletedItemText());
        await Expect(organization.RestoreButton(key)).ToBeVisibleAsync();
        await Expect(organization.DeleteNowButton(key)).ToBeVisibleAsync();
        await Expect(organization.DeleteOrganizationButton).ToBeVisibleAsync();

        await Step(4, "Click \"Restore\" of the project");
        await organization.RestoreButton(key).ClickAsync();
        await Expect(App.Toast($"Project {key} restored")).ToBeVisibleAsync();
        await Expect(organization.DeletedItem(key)).ToHaveCountAsync(0);

        await Step(5, "Open the organization's overview and click the project's card");
        var overview = new OrganizationOverview(App, project);
        await overview.OpenAsync();
        await Expect(overview.ProjectLink(project.Project)).ToBeVisibleAsync();
        await overview.ProjectLink(project.Project).ClickAsync();
        await App.ExpectAtAsync(project.Annotations);
    }

    // ORG-DEL-03: Delete now purges a deleted project, whose deep link then shows it purged.
    // Delete now of Recently deleted asks for the key again, without the counts, and starts the purge: the API's worker
    // purges within minutes (the mock at once), after which the list no longer has the project and its deep link says
    // when it was purged, without Restore or Delete now. The project comes from the JSON model (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(PurgedProjects))]
    [TestCase(537)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Deletion_DeleteNow_PurgesTheProject(DeletedProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);
        var key = KeyOf(project);

        await Step(2, "Delete the project from its Danger zone");
        await DeleteFromDangerZoneAsync(project);

        await Step(3, "Open the organization's settings and click \"Delete now\" of the project");
        var organization = new OrganizationSettingsPage(App, project);
        await organization.OpenAsync();
        var dialog = await organization.OpenDeleteNowAsync(key);
        await Expect(dialog.Description).ToHaveTextAsync("Its purge starts within a minute and cannot be undone: everything in the project is removed for good.");
        await Expect(dialog.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {key} to confirm");
        await Expect(dialog.CountsHeading).ToHaveCountAsync(0);

        await Step(4, "Type the key and click \"Delete now\"");
        await dialog.Dialog.TypeAndConfirmAsync("Delete now");
        var purging = $"The purge of project {key} starts";
        await Expect(App.Toast(purging)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(purging)).ToHaveTextAsync("Everything in it is removed for good within a few minutes; it can no longer be restored.");

        await Step(5, "Load the page again until the project is no longer listed");
        await organization.WaitUntilPurgedAsync(key, PurgeTimeout);

        await Step(6, "Open the project's annotations by their address");
        await App.GotoAsync(project.Annotations);
        var deleted = new DeletedTargetPage(App);
        await Expect(deleted.ProjectHeading(project)).ToBeVisibleAsync();
        await Expect(deleted.Summary).ToHaveTextAsync(DeletedTargetPage.PurgedSummary);
        await Expect(deleted.YourOrganizationsLink).ToBeVisibleAsync();
        await Expect(deleted.RestoreButton).ToHaveCountAsync(0);
        await Expect(deleted.DeleteNowButton).ToHaveCountAsync(0);
    }

    // ORG-DEL-04: An Owner deletes an organization with its projects, its deep link shows the deletion, and Organizations
    // restores it.
    // Any user may create an organization and owns it. Its settings list nothing deleted; Delete organization lists
    // every project that goes with it. The delete opens /orgs without the organization, which Recently deleted
    // organizations offers to restore; the organization's own address shows its deletion. Restore brings the
    // organization and its project back. The organization and its project come from the JSON model
    // (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedOrganizations))]
    [TestCase(538)]
    [DisposableProject]
    public async Task Deletion_Organization_RestoredOnOrganizations(DeletedOrganizationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new organization on the Organizations page");
        var created = await CreateDisposableOrganizationAsync(organization: model.Organization, project: model.Project);
        var organization = created.Organization;

        await Step(2, "Open \"Organization settings\" in the navigation");
        await App.NavigateAsync("Organization settings");
        await App.ExpectAtAsync(created.OrganizationSettings);
        var settings = new OrganizationSettingsPage(App, created);
        await Expect(settings.NothingDeleted).ToBeVisibleAsync();
        await Expect(settings.DangerZoneDescription).ToBeVisibleAsync();
        await Expect(settings.DeleteOrganizationButton).ToBeVisibleAsync();

        await Step(3, "Click \"Delete organization\"");
        var dialog = await settings.OpenDeleteOrganizationAsync();
        await Expect(dialog.ProjectsWarning(1)).ToBeVisibleAsync();
        await Expect(dialog.ListedProject(KeyOf(created))).ToBeVisibleAsync();
        await Expect(dialog.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {organization} to confirm");

        await Step(4, "Type the organization and click \"Delete organization\"");
        await dialog.Dialog.TypeAndConfirmAsync(OrganizationSettingsPage.DeleteOrganizationLabel);
        await App.ExpectAtAsync(created.Organizations);
        var deleted = $"Organization {organization} deleted";
        await Expect(App.Toast(deleted)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(deleted)).ToHaveTextAsync(RestorableUntil("Restorable on Organizations"));
        var organizations = new OrganizationsPage(App, created);
        await Expect(organizations.DeletedOrganization(organization)).ToContainTextAsync(DeletedOrganizationText());
        await Expect(organizations.RestoreOrganizationButton(organization)).ToBeVisibleAsync();
        await Expect(organizations.Organization(organization)).ToHaveCountAsync(0);

        await Step(5, "Open the organization's address");
        await App.GotoAsync(created.OrganizationOverview);
        var page = new DeletedTargetPage(App);
        await Expect(page.OrganizationHeading(organization)).ToBeVisibleAsync();
        await Expect(page.Summary).ToHaveTextAsync(DeletedTargetPage.RestorableSummary);
        await Expect(page.RestoreButton).ToBeVisibleAsync();
        await Expect(page.DeleteNowButton).ToBeVisibleAsync();

        await Step(6, "Click \"Your organizations\", then \"Restore\" of the organization");
        await page.YourOrganizationsLink.ClickAsync();
        await App.ExpectAtAsync(created.Organizations);
        await organizations.RestoreOrganizationButton(organization).ClickAsync();
        await Expect(App.Toast($"Organization {organization} restored")).ToBeVisibleAsync();
        await Expect(organizations.Organization(organization)).ToBeVisibleAsync();
        await Expect(organizations.Project(organization, created.Project)).ToHaveAccessibleNameAsync(new Regex($@"^{Regex.Escape(created.Project)}\s*Owner$"));
        await Expect(organizations.DeletedOrganization(organization)).ToHaveCountAsync(0);

        await Step(7, "Click the organization's link");
        await organizations.Organization(organization).ClickAsync();
        await App.ExpectAtAsync(created.OrganizationOverview);
        await Expect(new OrganizationOverview(App, created).ProjectLink(created.Project)).ToBeVisibleAsync();
    }

    // ORG-DEL-05: Delete a view on Views, see its deep link, and restore it with Show deleted.
    // Administrators delete any view but the default one. The deleted view leaves the list, its address shows its
    // deletion with a way back to Views, and Show deleted lists it with Restore and Delete now; Restore lists it again.
    // The project and the view come from the JSON model (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedViews))]
    [TestCase(539)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Deletion_View_ShowDeletedRestoresIt(DeletedViewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        Placeholders.Set("v", PlatformData.ViewName());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);
        var view = model.View;

        await Step(2, "Create a view on the project's Views page");
        var views = new ViewsPage(App, project);
        await views.OpenAsync();
        var created = await views.CreateViewAsync(view);
        await Expect(views.ViewDeleteButton(view)).ToBeVisibleAsync();
        await Expect(views.ViewDeleteButton(AppRoutes.DefaultView)).ToHaveCountAsync(0);

        await Step(3, "Click \"Delete\" of the view");
        await views.ViewDeleteButton(view).ClickAsync();
        var dialog = views.DeleteViewDialog(view);
        await dialog.Dialog.ExpectOpenAsync();
        await Expect(dialog.Description).ToHaveTextAsync(ViewsPage.DeleteViewDescription);
        await Expect(dialog.CountsHeading).ToBeVisibleAsync();
        await Expect(dialog.Count("0 annotations")).ToBeVisibleAsync();
        await Expect(dialog.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {view} to confirm");

        await Step(4, "Type the view's name and click \"Delete view\"");
        await dialog.Dialog.TypeAndConfirmAsync(ViewsPage.DeleteViewLabel);
        var deleted = $"View {view} deleted";
        await Expect(App.Toast(deleted)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(deleted)).ToHaveTextAsync(RestorableUntil(@"Restorable on Views \(Show deleted\)", escaped: true));
        await Expect(views.View(view)).ToHaveCountAsync(0);
        await Expect(views.View(AppRoutes.DefaultView)).ToBeVisibleAsync();

        await Step(5, "Open the view's annotations by their address");
        await App.GotoAsync(created.Annotations);
        var page = new DeletedTargetPage(App);
        await Expect(page.ViewHeading(created)).ToBeVisibleAsync();
        await Expect(page.Summary).ToHaveTextAsync(DeletedTargetPage.RestorableSummary);
        await Expect(page.RestoreButton).ToBeVisibleAsync();
        await Expect(page.DeleteNowButton).ToBeVisibleAsync();

        await Step(6, "Click \"Views of the project\" and switch on \"Show deleted\"");
        await page.ViewsOfTheProjectLink.ClickAsync();
        await App.ExpectAtAsync(project.Views);
        await Expect(views.View(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await views.ShowDeletedSwitch.ClickAsync();
        var row = views.DeletedViewRow(view);
        await Expect(row.GetByText(view, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row.GetByText("deleted", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync(DeletedViewText());
        await Expect(views.DeletedViewDeleteNowButton(view)).ToBeVisibleAsync();

        await Step(7, "Click \"Restore\" of the view");
        await views.DeletedViewRestoreButton(view).ClickAsync();
        await Expect(App.Toast($"View {view} restored")).ToBeVisibleAsync();
        await Expect(views.DeletedViewRow(view)).ToHaveCountAsync(0);
        await Expect(views.View(view)).ToBeVisibleAsync();
        await Expect(views.ViewDeleteButton(view)).ToBeVisibleAsync();

        await Step(8, "Click the view's link");
        await views.View(view).ClickAsync();
        await App.ExpectAtAsync(created.Annotations);
        await Expect(new AnnotationsPage(App, created).EmptyState).ToBeVisibleAsync();
    }

    // ORG-DEL-06: A deep link into a deleted project shows the deletion, and Restore opens the page again.
    // The address of any page of a deleted project shows who deleted it and until when it is restorable, with Restore
    // and Delete now for its Owner, instead of "You have no access here"; Restore opens the page of the address again.
    // The project comes from the JSON model (DeletionTests.json).
    [Test]
    [MethodDataSource(nameof(LinkedProjects))]
    [TestCase(540)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Deletion_DeepLinkToDeletedProject_RestoreReopensIt(DeletedProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        var model = Fill(declared);
        await SignInRecentlyAsync();

        await Step(1, "Create a new project on the organization's page");
        var project = await CreateDisposableProjectAsync(project: model.Project);

        await Step(2, "Delete the project from its Danger zone");
        await DeleteFromDangerZoneAsync(project);

        await Step(3, "Open the project's annotations by their address");
        await App.GotoAsync(project.Annotations);
        var page = new DeletedTargetPage(App);
        await Expect(page.ProjectHeading(project)).ToBeVisibleAsync();
        await Expect(page.Summary).ToHaveTextAsync(DeletedTargetPage.RestorableSummary);
        await Expect(page.RestoreButton).ToBeVisibleAsync();
        await Expect(page.DeleteNowButton).ToBeVisibleAsync();
        await Expect(page.YourOrganizationsLink).ToBeVisibleAsync();
        await Expect(App.NoAccessHeading).ToHaveCountAsync(0);

        await Step(4, "Click \"Restore\"");
        await page.RestoreButton.ClickAsync();
        await Expect(App.Toast($"Project {KeyOf(project)} restored")).ToBeVisibleAsync();
        await App.ExpectAtAsync(project.Annotations);
        await Expect(new AnnotationsPage(App, project).EmptyState).ToBeVisibleAsync();
        await Expect(page.AnyHeading).ToHaveCountAsync(0);
    }

    // ORG-DEL-07: Below Owner a member gets no Danger zone and no organization settings.
    // Only the Owners of a project or of its organization delete the project, and only the Owners of an organization
    // open its settings. A Reader (on the mock of a project whose organization she holds no role in) finds no Danger
    // zone on the project's Settings and no Organization settings in the navigation, and the organization's settings
    // show the lock without asking the API about deletions. The Reader stands for every role below Owner: the mock has
    // no user who is exactly an Administrator, and on a deployed target the pool's Admin may be an Owner.
    [Test]
    [TestCase(541)]
    [NoInputModel("It only opens the settings of the project and of the organization and the navigation as a Reader, and looks at them.")]
    [UserRole(Role.Reader)]
    public async Task Deletion_BelowOwner_NoDangerZoneOrOrganizationSettings()
    {
        await InstallRequestRecorderAsync();
        var settings = new ProjectSettingsPage(App, Routes);

        await Step(1, "Open the project's Settings at the Danger zone");
        await App.GotoAsync(Routes.Settings("danger-zone"));
        await App.WaitForReadyAsync();
        await Expect(settings.ProjectHeading).ToBeVisibleAsync();
        await Expect(settings.SecretsHeading).ToBeVisibleAsync();
        await Expect(settings.DangerZoneHeading).ToHaveCountAsync(0);
        await Expect(settings.DeleteProjectButton).ToHaveCountAsync(0);

        await Step(2, "Open the navigation");
        var menu = await App.MenuAsync();
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Overview", Exact = true })).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Routes.OrganizationOverview));
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Organization settings", Exact = true })).ToHaveCountAsync(0);
        await App.CloseMenuAsync();

        await Step(3, "Open the organization's settings by their address");
        var organization = new OrganizationSettingsPage(App, Routes);
        await organization.OpenAsync();
        await Expect(organization.OwnersOnlyHeading).ToBeVisibleAsync();
        await Expect(organization.OwnersOnly).ToBeVisibleAsync();
        await Expect(organization.RecentlyDeletedHeading).ToHaveCountAsync(0);
        await Expect(organization.DeleteOrganizationButton).ToHaveCountAsync(0);
        await Verify("the page sent no request to …/deletion, …/deletions or …/deletion-preview", async () =>
            await Assert.That((await RecordedRequestsAsync()).Select(request => request.Path).Where(path => path.Contains("/deletion", StringComparison.Ordinal))).IsEmpty()
                .Because("the lock asks the API about no deletion"));
    }

    // "<org>.<project>": the key a project's deletion asks for.
    private static string KeyOf(AppRoutes project)
    {
        return $"{project.Organization}.{project.Project}";
    }

    // "<where> until <date>." of a deletion's toast, the date in the user's or the project's format.
    private static Regex RestorableUntil(string where, bool escaped = false)
    {
        return new Regex($@"^{(escaped ? where : Regex.Escape(where))} until .+\.$");
    }

    // The project's settings, "Delete project", the key typed and "Delete project" in the dialog; returns once the app
    // opened the organization's overview with the toast "Project <key> deleted".
    private async Task DeleteFromDangerZoneAsync(AppRoutes project)
    {
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.DeleteProjectAsync();
        await App.ExpectAtAsync(project.OrganizationOverview);
        await Expect(App.Toast($"Project {KeyOf(project)} deleted")).ToBeVisibleAsync();
    }

    // An item of Recently deleted: "Deleted <when> by <who>. The purge starts on <date>.".
    [GeneratedRegex(@"Deleted [\s\S]+ by [\s\S]+\.\s*The purge starts on [\s\S]+\.")]
    private static partial Regex DeletedItemText();

    // An item of Recently deleted organizations: "Deleted <when> with 1 project. Restorable until <date>.".
    [GeneratedRegex(@"Deleted [\s\S]+ with 1 project\.\s*Restorable until [\s\S]+\.")]
    private static partial Regex DeletedOrganizationText();

    // A deleted view's row: "Deleted <when> by <who>. Restorable until <date>.".
    [GeneratedRegex(@"Deleted [\s\S]+ by [\s\S]+\.\s*Restorable until [\s\S]+\.")]
    private static partial Regex DeletedViewText();
}
