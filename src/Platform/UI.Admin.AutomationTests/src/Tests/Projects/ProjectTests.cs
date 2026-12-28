using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// Projects: New project on the organization overview, its validation, and who may create one.
[Area(Area.Projects)]
public sealed partial class ProjectTests : PlatformTest
{
    // The model of Project_Create_OpensSettings (JsonModels).
    public static IEnumerable<TestDataRow<NewProjectModel>> NewProjects()
        => JsonModels.Read<NewProjectModel>(typeof(ProjectTests), nameof(Project_Create_OpensSettings));

    // The model of Project_CreateInvalid_ShowsFieldErrors (JsonModels).
    public static IEnumerable<TestDataRow<InvalidProjectModel>> InvalidProjects()
        => JsonModels.Read<InvalidProjectModel>(typeof(ProjectTests), nameof(Project_CreateInvalid_ShowsFieldErrors));

    // ORG-PRJ-01: New project opens its annotations and its Settings show the description.
    // Only an Owner of the organization may create a project. A new project with a description, in the target's
    // organization, opens its annotations; its Settings, reached through the navigation, show the description. On a
    // deployed target the project is deleted and purged when the test ends. The project and its description come from
    // the JSON model (ProjectTests.json).
    [Test]
    [MethodDataSource(nameof(NewProjects))]
    [Elementary]
    [TestCase(5)]
    [UserRole(Role.Owner)]
    public async Task Project_Create_OpensSettings(NewProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("prj", PlatformData.ProjectKey());
        Placeholders.Set("description", PlatformData.Description(200));
        var (project, description) = Fill(declared);
        var created = Routes with { Project = project, View = AppRoutes.DefaultView };

        var overview = new OrganizationOverview(App, Routes);

        await Step(1, "Open the overview of the organization");
        await overview.OpenAsync();

        await Step(2, "Click \"New project\", fill \"Project\" and \"Description\", click \"Create project\"");
        await overview.CreateProjectAsync(project, description);
        DeleteDisposableTargetAtCleanup($"{Routes.Organization}.{project}");
        await Expect(App.Toast($"Project {project} created")).ToBeVisibleAsync();

        await Step(3, "Check the page the app opened");
        await App.ExpectAtAsync(created.Annotations);

        await Step(4, "Open \"Settings\" in the navigation");
        await App.NavigateAsync("Settings");
        await App.ExpectAtAsync(created.Settings());
        var settings = new ProjectSettingsPage(App, created);
        await Expect(settings.Description).ToHaveValueAsync(description);
        await Expect(settings.SaveDescriptionButton).ToBeDisabledAsync();
    }

    // ORG-PRJ-02: New project validates the name and rejects an existing project.
    // The client shows the first error of each field under it, after each submit: the empty name, a name against the
    // pattern, a reserved project name and a description over 500 characters. The target's own project passes the
    // client, and the API refuses it as a conflict, shown under Project without a toast. Cancel stays on the overview
    // and creates nothing. The names and the length of the description come from the JSON model (ProjectTests.json).
    [Test]
    [MethodDataSource(nameof(InvalidProjects))]
    [TestCase(26)]
    [UserRole(Role.Owner)]
    public async Task Project_CreateInvalid_ShowsFieldErrors(InvalidProjectModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);

        var overview = new OrganizationOverview(App, Routes);

        await Step(1, "Open the overview of the organization and click \"New project\"");
        await overview.OpenAsync();
        await overview.OpenNewProjectAsync();
        await Expect(overview.NewProjectMessage($"The project is created in {Routes.Organization}; you become its owner.")).ToBeVisibleAsync();

        await Step(2, "Click \"Create project\" with the fields empty");
        await overview.CreateProjectButton.ClickAsync();
        await Expect(overview.ProjectName).ToHaveAccessibleDescriptionAsync("Enter a project name.");
        await Expect(overview.NewProjectDialog).ToBeVisibleAsync();

        await Step(3, "Fill \"Project\" with \"Bad_Name\" and click \"Create project\"");
        await overview.ProjectName.FillAsync(model.MalformedName);
        await overview.CreateProjectButton.ClickAsync();
        await Expect(overview.ProjectName).ToHaveAccessibleDescriptionAsync(NameRules.PatternMessage);

        await Step(4, "Fill \"Project\" with \"settings\" and click \"Create project\"");
        await overview.ProjectName.FillAsync(model.ReservedName);
        await overview.CreateProjectButton.ClickAsync();
        await Expect(overview.ProjectName).ToHaveAccessibleDescriptionAsync("This project name is reserved.");

        await Step(5, "Fill a new project and a description of 501 characters; click \"Create project\"");
        await overview.ProjectName.FillAsync(model.Project);
        await overview.ProjectDescription.FillAsync(PlatformData.Text(model.DescriptionLength));
        await overview.CreateProjectButton.ClickAsync();
        await Expect(overview.ProjectDescription).ToHaveAccessibleDescriptionAsync("At most 500 characters.");
        await Expect(overview.NewProjectMessage("This project name is reserved.")).ToHaveCountAsync(0);

        await Step(6, "Fill the target project, clear the description; click \"Create project\"");

        // The target's project exists: the API answers 409, which the form shows under Project; nothing is created, so
        // no toast follows and the page stays on the overview.
        await overview.ProjectName.FillAsync(Routes.Project);
        await overview.ProjectDescription.FillAsync(string.Empty);
        await overview.CreateProjectButton.ClickAsync();
        await Expect(overview.ProjectName).ToHaveAccessibleDescriptionAsync("A project with this name already exists.");
        await Expect(App.Notifications.GetByText(ProjectCreatedToast())).ToHaveCountAsync(0);
        await Expect(overview.NewProjectDialog).ToBeVisibleAsync();
        await App.ExpectAtAsync(Routes.OrganizationOverview);

        await Step(7, "Click \"Cancel\"");
        await overview.NewProjectCancelButton.ClickAsync();
        await Expect(overview.NewProjectDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.OrganizationOverview);
        await Expect(overview.ProjectLink(model.Project)).ToHaveCountAsync(0);
    }

    // ORG-PRJ-03: A project member without an organization role cannot create projects.
    // On the mock, Ada is the Reader of northwind/portal and holds no role on northwind: /orgs marks the organization
    // "Project member" and lists the project with Reader, and the overview says "Member of some projects", shows the
    // project's card, explains that project roles do not grant the organization's, and disables New project. Mock only:
    // on a deployed target this needs an organization that another identity owns.
    [Test]
    [TestCase(28)]
    [NoInputModel("It only opens Organizations and an organization's overview as a member of one project, and looks at them.")]
    [UserRole(Role.Reader)]
    [MockOnly("a project role without an organization role, which the default dataset gives Ada in northwind/portal")]
    public async Task Project_CreateWithoutOrganizationRole_IsDisabled()
    {
        var organizations = new OrganizationsPage(App, Routes);

        await Step(1, "Open Organizations");
        await organizations.OpenAsync();
        await Expect(organizations.Organization(Routes.Organization)).ToBeVisibleAsync();
        await Expect(organizations.OrganizationRoleBadge(Routes.Organization, "Project member")).ToBeVisibleAsync();
        await Expect(organizations.Project(Routes.Organization, Routes.Project)).ToHaveAccessibleNameAsync(new Regex($@"^{Regex.Escape(Routes.Project)}\s*Reader$"));

        await Step(2, "Click the organization's link");
        await organizations.Organization(Routes.Organization).ClickAsync();
        await App.ExpectAtAsync(Routes.OrganizationOverview);
        var overview = new OrganizationOverview(App, Routes);
        await Expect(overview.Heading).ToBeVisibleAsync();
        await Expect(overview.HeadingBadge("Member of some projects")).ToBeVisibleAsync();

        await Step(3, "Check \"Projects\"");
        await Expect(overview.ProjectLink(Routes.Project)).ToBeVisibleAsync();
        await Expect(overview.ProjectCardRoleBadge(Routes.Project, "Reader")).ToBeVisibleAsync();
        await Expect(overview.ProjectCardKey(Routes.Project)).ToBeVisibleAsync();

        await Step(4, "Check below the projects");
        await Expect(overview.NoOrganizationRoleNote).ToBeVisibleAsync();

        await Step(5, "Check \"New project\" in the navbar");

        // Not hovered: a disabled button does not dispatch pointer events in every engine, so its tooltip "Requires the
        // Owner role" is left out.
        await Expect(overview.NewProjectButton).ToBeDisabledAsync();
    }

    [GeneratedRegex("^Project .+ created$")]
    private static partial Regex ProjectCreatedToast();
}
