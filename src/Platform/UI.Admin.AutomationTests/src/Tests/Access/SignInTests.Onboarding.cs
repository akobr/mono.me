using System.Text.Json;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The onboarding wizard of Sign In and Account (ACC-SGN-06 to ACC-SGN-13, ACC-SGN-15 and ACC-SGN-16): its steps
// Welcome, Residency, Security, Exhibition and Organization, the ways between them, its three ends and Sign out, and the
// question of its last step, how the person signs up and the age (424-357). Mock only, in the new-user scenario, where
// Ada Lovelace is signed in without an account: every pool user of a deployed target has one. Each test builds its own
// App, because the first navigation of PlatformTest.App would add the default scenario. The ends answer the question of
// the last step as a business, at least 18, the case they had before it was asked, but ACC-SGN-16, a private person.
public sealed partial class SignInTests
{
    // The exhibition of the mock: the project exhibition/exhibition of Grace Hopper, with a small catalog, which any
    // user may join as a Reader.
    private static readonly AppRoutes Exhibition = AppRoutes.Parse("exhibition/exhibition");

    // The model of Onboarding_NewUser_CreatesFirstOrganization (JsonModels).
    public static IEnumerable<TestDataRow<FirstOrganizationModel>> FirstOrganizations()
        => JsonModels.Read<FirstOrganizationModel>(typeof(SignInTests), nameof(Onboarding_NewUser_CreatesFirstOrganization));

    // The model of Onboarding_Steps_MoveBackAndForthAndKeepInput (JsonModels).
    public static IEnumerable<TestDataRow<OnboardingDraftModel>> OnboardingDrafts()
        => JsonModels.Read<OnboardingDraftModel>(typeof(SignInTests), nameof(Onboarding_Steps_MoveBackAndForthAndKeepInput));

    // The model of Onboarding_JoinExhibitionWithOrganization_OpensItAsReader (JsonModels).
    public static IEnumerable<TestDataRow<ExhibitionVisitModel>> ExhibitionVisits()
        => JsonModels.Read<ExhibitionVisitModel>(typeof(SignInTests), nameof(Onboarding_JoinExhibitionWithOrganization_OpensItAsReader));

    // The model of Onboarding_JoinOnlyExhibition_CreatesOrganizationLater (JsonModels).
    public static IEnumerable<TestDataRow<SignUpModel>> ExhibitionOnlySignUps()
        => JsonModels.Read<SignUpModel>(typeof(SignInTests), nameof(Onboarding_JoinOnlyExhibition_CreatesOrganizationLater));

    // The model of Onboarding_WithoutSignUpAnswers_EndsNothing (JsonModels).
    public static IEnumerable<TestDataRow<SignUpModel>> UnansweredSignUps()
        => JsonModels.Read<SignUpModel>(typeof(SignInTests), nameof(Onboarding_WithoutSignUpAnswers_EndsNothing));

    // The model of Onboarding_PrivatePerson_AcceptsLicenseWithoutDataProcessing (JsonModels).
    public static IEnumerable<TestDataRow<SignUpModel>> PrivateSignUps()
        => JsonModels.Read<SignUpModel>(typeof(SignInTests), nameof(Onboarding_PrivatePerson_AcceptsLicenseWithoutDataProcessing));

    // ACC-SGN-06: A new user passes the onboarding steps and creates the first organization and project.
    // In the mock's new-user scenario Ada Lovelace has no account, so the app opens onboarding on its first step; Next
    // leads through Residency, Security and Exhibition to the organization form. Answered as a business, it names the
    // two agreements under it, refuses empty and reserved names, then creates the organization and the project, whose
    // card shows the trimmed description. The answer, the names and the description come from the JSON model
    // (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(FirstOrganizations))]
    [TestCase(21)]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_NewUser_CreatesFirstOrganization(FirstOrganizationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        Placeholders.Set("description", PlatformData.Description(200));
        var model = Fill(declared);
        var created = new AppRoutes(model.Organization, model.Project, AppRoutes.DefaultView);

        // The product drops the spaces around the description.
        var description = model.Description.Trim();

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        await Step(1, "Open the app as a new user");
        await app.GotoAsync(created.Home);
        var onboarding = new OnboardingPage(app, created);
        await onboarding.WaitForAsync();
        await Expect(onboarding.Heading).ToHaveTextAsync("Welcome, Ada Lovelace");
        await onboarding.ExpectStepsAsync("Step 1: Welcome", "Step 2: Residency", "Step 3: Security", "Step 4: Exhibition", "Step 5: Organization");
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 1: Welcome");
        await Expect(onboarding.StepHeading(OnboardingPage.WelcomeHeading)).ToBeVisibleAsync();

        await Step(2, "Click \"Next\" four times");
        await onboarding.NextAsync(OnboardingPage.ResidencyHeading);
        await onboarding.NextAsync(OnboardingPage.SecurityHeading);
        await onboarding.NextAsync(OnboardingPage.ExhibitionHeading);
        await onboarding.NextAsync(OnboardingPage.OrganizationHeading);
        await Expect(onboarding.Intro).ToBeVisibleAsync();
        await Expect(onboarding.CreateAndContinueButton).ToBeVisibleAsync();

        await Step(3, "Read the agreements and their links under the form");

        // Both ways to end create the account, so the agreements stand under the form: the CLA until the question is
        // answered, then those of a business.
        await Expect(onboarding.SignUpGroup).ToBeVisibleAsync();
        await Expect(onboarding.SignUpOption(OnboardingPage.AsBusiness)).Not.ToBeCheckedAsync();
        await Expect(onboarding.SignUpOption(OnboardingPage.AsPrivatePerson)).Not.ToBeCheckedAsync();
        await Expect(onboarding.Text(OnboardingPage.AsBusinessDescriptionText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.AsPrivatePersonDescriptionText)).ToBeVisibleAsync();
        await Expect(onboarding.AgeCheckbox).Not.ToBeCheckedAsync();
        await Expect(onboarding.Agreements).ToHaveTextAsync(OnboardingPage.AgreementsNoAnswerText);
        await onboarding.ExpectLinksAsync(("Customer License Agreement", "https://42for.software/legal/customer-license-agreement"));

        await onboarding.AnswerAsync(model.SignUpAs);
        await Expect(onboarding.Agreements).ToHaveTextAsync(OnboardingPage.AgreementsBusinessText);
        await onboarding.ExpectLinksAsync(
            ("Customer License Agreement", "https://42for.software/legal/customer-license-agreement"),
            ("Data Processing Agreement", "https://42for.software/legal/data-processing-agreement"));

        await Step(4, "Click \"Create and continue\" with empty fields");
        await onboarding.SubmitAsync();
        await Expect(onboarding.FieldError("Enter a organization name.")).ToBeVisibleAsync();
        await Expect(onboarding.FieldError("Enter a project name.")).ToBeVisibleAsync();

        await Step(5, "Type \"invitations\" in \"Organization\" and click \"Create and continue\"");
        await onboarding.OrganizationField.FillAsync(model.ReservedOrganization);
        await onboarding.SubmitAsync();
        await Expect(onboarding.FieldError("This organization name is reserved.")).ToBeVisibleAsync();

        await Step(6, "Fill the organization, the first project and the description, and click \"Create and continue\"");
        await onboarding.CreateAsync(model.Organization, model.Project, model.Description);
        await app.ExpectAtAsync(created.Annotations);
        await Expect(new AnnotationsPage(app, created).EmptyState).ToBeVisibleAsync();

        await Step(7, "Open the organization");
        var overview = new OrganizationOverview(app, created);
        await overview.OpenAsync();
        var card = overview.ProjectCard(model.Project);
        await Expect(card.GetByText("Owner", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(card.GetByText($"{model.Organization}.{model.Project}", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(overview.ProjectCardDescription(model.Project)).ToHaveTextAsync(description);
        await Expect(overview.ProjectCardDescription(model.Project)).ToHaveAttributeAsync("title", description);
    }

    // ACC-SGN-07: The welcome and residency steps of onboarding introduce the platform, state the EU hosting and list
    // the sub-processors.
    // The first step meets the user with the platform, its motto, its pricing and a link to the documentation. The
    // second says in its heading and in bold that customer data, machine access and AI data processing stay in the EU.
    // Its list names the four sub-processors, each with its region and purpose; the entry of WorkOS says what it
    // receives and that 2S makes and records every authorization decision in the EU. Its two links open the cloud
    // hosting and the list of sub-processors in a new tab.
    [Test]
    [TestCase(492)]
    [NoInputModel("It only opens the welcome and residency steps of the onboarding and reads their texts and links.")]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_WelcomeAndResidency_StateEuHostingAndSubProcessors()
    {
        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, Routes);
        await Step(1, "Open the onboarding as a new user");
        await onboarding.OpenAsync();
        await Expect(onboarding.StepHeading(OnboardingPage.WelcomeHeading)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.MottoText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.PricingText)).ToBeVisibleAsync();
        await onboarding.ExpectLinksAsync(("Documentation", "https://42for.net/platform/introduction"));

        await Step(2, "Click \"Next\"");
        await onboarding.NextAsync(OnboardingPage.ResidencyHeading);
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 2: Residency");
        await Expect(onboarding.HostingLead).ToBeVisibleAsync();

        await Step(3, "Read the list \"Sub-processors\"");
        await Expect(onboarding.Topic("Sub-processors")).ToBeVisibleAsync();
        var subProcessors = new (string Name, string Region, string[] Texts)[]
        {
            ("Microsoft Azure", "EU only", ["Hosting, storage, secrets, logs"]),
            ("Sentry", "EU only", ["Error reporting"]),
            ("PostHog", "EU only", ["Product analytics"]),
            ("WorkOS", "USA", [OnboardingPage.WorkOsPurposeText, OnboardingPage.WorkOsNoteText]),
        };
        await Expect(onboarding.SubProcessors).ToHaveCountAsync(subProcessors.Length);
        for (var index = 0; index < subProcessors.Length; index++)
        {
            var (name, region, texts) = subProcessors[index];
            var entry = onboarding.SubProcessors.Nth(index);
            await Expect(entry.GetByText(name, new() { Exact = true })).ToBeVisibleAsync();
            await Expect(entry.GetByText(region, new() { Exact = true })).ToBeVisibleAsync();
            foreach (var text in texts)
            {
                await Expect(entry.GetByText(text, new() { Exact = true })).ToBeVisibleAsync();
            }
        }

        await Step(4, "Read the links below the list");
        await onboarding.ExpectLinksAsync(
            ("Cloud hosting", "https://42for.net/platform/cloud"),
            ("Sub-processors list", "https://42for.software/legal/sub-processors"));
    }

    // ACC-SGN-08: The security step of onboarding explains secrets, machines, people and security testing and links to
    // the details.
    // The security step, opened by its address, has a lead and four sections in this order: Secrets, Machines and
    // pipelines, People (with the three safeguards and the way to an EU-only identity provider) and Security testing;
    // its three links open the security details, the authentication of machines and the self-hosting option in a new
    // tab.
    [Test]
    [TestCase(493)]
    [NoInputModel("It only opens the security step of the onboarding and reads its texts and links.")]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_Security_ExplainsSafeguardsAndLinksToDetails()
    {
        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, Routes);
        await Step(1, "Open the security step of the onboarding as a new user");
        await onboarding.OpenAsync("security");
        await Expect(onboarding.StepHeading(OnboardingPage.SecurityHeading)).ToBeVisibleAsync();
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 3: Security");
        await Expect(onboarding.Text(OnboardingPage.SecurityLeadText)).ToBeVisibleAsync();

        await Step(2, "Read the sections");
        await Expect(onboarding.Topics).ToHaveTextAsync(["Secrets", "Machines and pipelines", "People", "Security testing"]);
        await Expect(onboarding.Text(OnboardingPage.SecretsText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.MachinesText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.PeopleText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.IdentityProviderText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.SecurityTestingText)).ToBeVisibleAsync();

        await Step(3, "Read the links below the text");
        await onboarding.ExpectLinksAsync(
            ("Security details", "https://42for.net/platform/security"),
            ("Authentication of machines", "https://42for.net/platform/auth-machine"),
            ("Self-hosting option", "https://42for.net/platform/self-hosting"));
    }

    // ACC-SGN-09: Back, Next, the step list and the browser's back move between the onboarding steps and keep what was
    // entered.
    // The first step has no Back. Next and Back move one step and name it in the address; the step list opens any
    // step. The choice of the exhibition is in the address too, and the organization form keeps a typed name over Back
    // and Next. The browser's back returns to the exhibition step with its box checked, and so does a reload. The name
    // comes from the JSON model (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(OnboardingDrafts))]
    [TestCase(494)]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_Steps_MoveBackAndForthAndKeepInput(OnboardingDraftModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        var model = Fill(declared);

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, Routes);
        await Step(1, "Open the onboarding as a new user");
        await onboarding.OpenAsync();
        await Expect(onboarding.StepHeading(OnboardingPage.WelcomeHeading)).ToBeVisibleAsync();
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 1: Welcome");

        // The Back of the form is in the page, hidden with its step.
        await Expect(onboarding.BackButton).ToBeHiddenAsync();
        await app.ExpectQueryAsync("step", null);

        await Step(2, "Click \"Next\" twice");
        await onboarding.NextAsync(OnboardingPage.ResidencyHeading);
        await app.ExpectAtAsync(Routes.Onboarding);
        await app.ExpectQueryAsync("step", "residency");
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 2: Residency");

        await onboarding.NextAsync(OnboardingPage.SecurityHeading);
        await app.ExpectQueryAsync("step", "security");
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 3: Security");

        await Step(3, "Click \"Back\" twice");
        await onboarding.BackAsync(OnboardingPage.ResidencyHeading);
        await app.ExpectQueryAsync("step", "residency");
        await onboarding.BackAsync(OnboardingPage.WelcomeHeading);
        await app.ExpectAtAsync(Routes.Onboarding);
        await app.ExpectQueryAsync("step", null);
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 1: Welcome");

        await Step(4, "Click \"Step 4: Exhibition\" and check \"Show me the exhibition\"");
        await onboarding.SelectStepAsync("Step 4: Exhibition", OnboardingPage.ExhibitionHeading);
        await Expect(onboarding.JoinExhibitionCheckbox).Not.ToBeCheckedAsync();
        await onboarding.ChooseExhibitionAsync();
        await app.ExpectQueryAsync("step", "exhibition");
        await app.ExpectQueryAsync("join", "1");

        await Step(5, "Click \"Step 5: Organization\", type the name, click \"Back\", then \"Next\"");
        await onboarding.SelectStepAsync("Step 5: Organization", OnboardingPage.OrganizationHeading);
        await onboarding.OrganizationField.FillAsync(model.Organization);
        await onboarding.BackAsync(OnboardingPage.ExhibitionHeading);
        await Expect(onboarding.OrganizationField).ToBeHiddenAsync();
        await onboarding.NextAsync(OnboardingPage.OrganizationHeading);
        await Expect(onboarding.OrganizationField).ToHaveValueAsync(model.Organization);
        await Expect(onboarding.JoiningExhibition).ToBeVisibleAsync();

        await Step(6, "Go back in the browser's history");

        // The choice came with the step: both are in the address of the history entry.
        await Page.GoBackAsync();
        await Expect(onboarding.StepHeading(OnboardingPage.ExhibitionHeading)).ToBeVisibleAsync();
        await Expect(onboarding.JoinExhibitionCheckbox).ToBeCheckedAsync();

        await Step(7, "Reload the page");
        await Page.ReloadAsync();
        await Expect(onboarding.StepHeading(OnboardingPage.ExhibitionHeading)).ToBeVisibleAsync();
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 4: Exhibition");
        await Expect(onboarding.JoinExhibitionCheckbox).ToBeCheckedAsync();
    }

    // ACC-SGN-10: A new user joins the exhibition with an own organization and opens it as a Reader.
    // The exhibition step tells the story of the demo and what it shows; its box "Show me the exhibition" is unchecked
    // at first and says what joining does. Checked, the last step says so; the form creates the organization and the
    // wizard ends in its project with a toast that links to the exhibition. /orgs lists the own organization as Owner
    // and the exhibition's as a project member with the Reader role, and the exhibition's catalog has annotations and no
    // create action. The answer, the names and the annotation it looks up come from the JSON model (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(ExhibitionVisits))]
    [TestCase(495)]
    [MockOnly("the new-user scenario, a signed-in user without an account, and the exhibition of the mock")]
    public async Task Onboarding_JoinExhibitionWithOrganization_OpensItAsReader(ExhibitionVisitModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);
        var created = new AppRoutes(model.Organization, model.Project, AppRoutes.DefaultView);

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, created);
        await Step(1, "Open the exhibition step of the onboarding as a new user");
        await onboarding.OpenAsync("exhibition");
        await Expect(onboarding.StepHeading(OnboardingPage.ExhibitionHeading)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.ExhibitionText)).ToBeVisibleAsync();
        await Expect(onboarding.Text(OnboardingPage.ExhibitionPromiseText)).ToBeVisibleAsync();
        await Expect(onboarding.JoinExhibitionCheckbox).Not.ToBeCheckedAsync();
        await Expect(onboarding.ExhibitionChoiceDescription).ToBeVisibleAsync();

        await Step(2, "Check \"Show me the exhibition\" and click \"Next\"");
        await onboarding.ChooseExhibitionAsync();
        await onboarding.NextAsync(OnboardingPage.OrganizationHeading);
        await Expect(onboarding.JoiningExhibition).ToBeVisibleAsync();
        await Expect(onboarding.ExhibitionOnlyButton).ToBeVisibleAsync();

        await Step(3, "Fill the organization and the first project and click \"Create and continue\"");

        // The wizard ends in the own project, so the toast is the way to the exhibition; it stays 10 seconds.
        await onboarding.AnswerAsync(model.SignUpAs);
        await onboarding.CreateAsync(model.Organization, model.Project);
        var joined = app.ToastItem("You joined the exhibition");
        await Expect(joined).ToBeVisibleAsync();
        await Expect(joined.GetByRole(AriaRole.Link, new() { Name = "Open the exhibition", Exact = true })).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Exhibition.Annotations));
        await app.ExpectAtAsync(created.Annotations);

        await Step(4, "Open the Organizations page");

        // The membership is the project's only: no role in the organization of the exhibition.
        var organizations = new OrganizationsPage(app, created);
        await organizations.OpenAsync();
        await Expect(organizations.OrganizationRoleBadge(model.Organization, "Owner")).ToBeVisibleAsync();
        await Expect(organizations.OrganizationRoleBadge(Exhibition.Organization, "Project member")).ToBeVisibleAsync();
        var exhibitionLink = organizations.Project(Exhibition.Organization, Exhibition.Project);
        await Expect(exhibitionLink).ToHaveAccessibleNameAsync("exhibition Reader");
        await Expect(exhibitionLink).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Exhibition.Annotations));

        await Step(5, "Open the exhibition's annotations");

        // A Reader browses the catalog and creates nothing.
        var catalog = new AnnotationsPage(app, Exhibition);
        await catalog.OpenAsync();
        await Expect(catalog.AnnotationRows.First).ToBeVisibleAsync();
        await catalog.FilterAsync($"key:{model.Subject}");
        await Expect(catalog.Item(model.Subject)).ToBeVisibleAsync();
        await catalog.ExpectNoCreateActionsAsync();
    }

    // ACC-SGN-11: A new user joins only the exhibition and creates an organization later.
    // The last step offers "Continue with the exhibition only" once the exhibition is chosen. It joins without an
    // organization and opens the exhibition, with a toast that needs no link. The user has an account from then on, so
    // /onboarding opens the exhibition again, and the own organization comes from New organization on /orgs. The answer
    // and the names come from the JSON model (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(ExhibitionOnlySignUps))]
    [TestCase(496)]
    [MockOnly("the new-user scenario, a signed-in user without an account, and the exhibition of the mock")]
    public async Task Onboarding_JoinOnlyExhibition_CreatesOrganizationLater(SignUpModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);
        var created = new AppRoutes(model.Organization, model.Project, AppRoutes.DefaultView);

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, created);
        await Step(1, "Open the organization step of the onboarding as a new user");
        await onboarding.OpenAsync("organization");
        await Expect(onboarding.StepHeading(OnboardingPage.OrganizationHeading)).ToBeVisibleAsync();

        // The second way to end comes with the choice.
        await Expect(onboarding.JoiningExhibition).ToBeHiddenAsync();
        await Expect(onboarding.ExhibitionOnlyButton).ToBeHiddenAsync();

        await Step(2, "Click \"Step 4: Exhibition\", check \"Show me the exhibition\" and click \"Next\"");
        await onboarding.SelectStepAsync("Step 4: Exhibition", OnboardingPage.ExhibitionHeading);
        await onboarding.ChooseExhibitionAsync();
        await onboarding.NextAsync(OnboardingPage.OrganizationHeading);
        await Expect(onboarding.JoiningExhibition).ToBeVisibleAsync();
        await Expect(onboarding.ExhibitionOnlyButton).ToBeVisibleAsync();

        await Step(3, "Click \"Continue with the exhibition only\"");

        // The join created the account. The user lands in the exhibition, so the toast has no link to it.
        await onboarding.AnswerAsync(model.SignUpAs);
        await onboarding.ContinueWithExhibitionOnlyAsync();
        await Expect(app.Toast("You joined the exhibition")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Open the exhibition", Exact = true })).ToHaveCountAsync(0);
        await app.ExpectAtAsync(Exhibition.Annotations);
        await app.WaitForReadyAsync();
        await Expect(app.UserMenu).ToHaveAccessibleNameAsync("User menu for Ada Lovelace");
        await new AnnotationsPage(app, Exhibition).WaitForCatalogAsync();

        await Step(4, "Open the onboarding again");

        // With an account, onboarding is over: the auth guard replaces it with "/", which opens the last context.
        await app.GotoAsync(created.Onboarding);
        await app.ExpectAtAsync(Exhibition.Annotations);
        await Expect(onboarding.StepList).ToHaveCountAsync(0);

        await Step(5, "Create a new organization on the Organizations page");
        var organizations = new OrganizationsPage(app, created);
        await organizations.OpenAsync();
        await Expect(organizations.OrganizationRoleBadge(Exhibition.Organization, "Project member")).ToBeVisibleAsync();
        await organizations.OpenNewOrganizationAsync();
        await organizations.SubmitNewOrganizationAsync(model.Organization, model.Project);
        await app.ExpectAtAsync(created.Annotations);

        await Step(6, "Open the Organizations page again");

        // A new load of /orgs reads the account again.
        await organizations.OpenAsync();
        await Expect(organizations.OrganizationRoleBadge(model.Organization, "Owner")).ToBeVisibleAsync();
        await Expect(organizations.OrganizationRoleBadge(Exhibition.Organization, "Project member")).ToBeVisibleAsync();
    }

    // ACC-SGN-12: Onboarding has no exhibition step when the deployment has none.
    // The mock's exhibition is turned off after the first load of the wizard, which asks for it once per page load.
    // Opened again, the wizard has four steps and Next leads from Security to the organization form, without the
    // second way to end; the address of the exhibition step shows the first step.
    [Test]
    [TestCase(497)]
    [NoInputModel("It only turns the mock's exhibition off, clicks through the steps of the onboarding and opens the address of the missing step.")]
    [MockOnly("the new-user scenario, and the hook that turns the exhibition of the mock off")]
    public async Task Onboarding_NoExhibition_HasFourSteps()
    {
        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, Routes);
        await onboarding.OpenAsync();
        await Expect(onboarding.Steps).ToHaveCountAsync(5);

        await Step(1, "Turn the exhibition off and open the onboarding again");
        await new MockApi(app, Routes).SetExhibitionAsync(null);
        await onboarding.OpenAsync();
        await onboarding.ExpectStepsAsync("Step 1: Welcome", "Step 2: Residency", "Step 3: Security", "Step 4: Organization");

        await Step(2, "Click \"Next\" three times");
        await onboarding.NextAsync(OnboardingPage.ResidencyHeading);
        await onboarding.NextAsync(OnboardingPage.SecurityHeading);
        await onboarding.NextAsync(OnboardingPage.OrganizationHeading);
        await app.ExpectAtAsync(Routes.Onboarding);
        await app.ExpectQueryAsync("step", "organization");
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 4: Organization");
        await Expect(onboarding.ExhibitionOnlyButton).ToBeHiddenAsync();

        await Step(3, "Open the exhibition step's address");

        // The address of the missing step is the first step.
        await onboarding.OpenAsync("exhibition");
        await Expect(onboarding.StepHeading(OnboardingPage.WelcomeHeading)).ToBeVisibleAsync();
        await Expect(onboarding.CurrentStep).ToHaveAccessibleNameAsync("Step 1: Welcome");
    }

    // ACC-SGN-13: Sign out on onboarding returns to the sign-in page.
    // Sign out is below the card on every step; from the security step it signs the user out and opens /login.
    [Test]
    [TestCase(498)]
    [NoInputModel("It only opens the security step of the onboarding and signs out.")]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_SignOut_ReturnsToSignIn()
    {
        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, Routes);
        await Step(1, "Open the security step of the onboarding as a new user");
        await onboarding.OpenAsync("security");
        await Expect(onboarding.StepHeading(OnboardingPage.SecurityHeading)).ToBeVisibleAsync();
        await Expect(onboarding.SignOutButton).ToBeVisibleAsync();

        await Step(2, "Click \"Sign out\"");
        await onboarding.SignOutButton.ClickAsync();
        await app.ExpectAtAsync(Routes.Login());
        await Expect(new LoginPage(app).Heading).ToBeVisibleAsync();
    }

    // ACC-SGN-15: The wizard ends only with the answer to how the person signs up and the age confirmed.
    // The organization step asks "How do you sign up?" with no answer chosen and has the box of the age unchecked.
    // Create and continue with the names alone shows an error for each, moves the focus to the question and creates
    // no account; answered, only the age's error stays and the focus moves to its box; with both, the wizard ends in
    // the new project. The answer and the names come from the JSON model (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(UnansweredSignUps))]
    [TestCase(516)]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_WithoutSignUpAnswers_EndsNothing(SignUpModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);
        var created = new AppRoutes(model.Organization, model.Project, AppRoutes.DefaultView);
        await InstallRequestRecorderAsync();

        await Step(1, "Open /onboarding?step=organization with the \"new-user\" scenario");

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, created);
        await onboarding.OpenAsync("organization");
        await Expect(onboarding.StepHeading(OnboardingPage.OrganizationHeading)).ToBeVisibleAsync();
        await Expect(onboarding.SignUpGroup).ToBeVisibleAsync();
        await Expect(onboarding.SignUpOption(OnboardingPage.AsBusiness)).Not.ToBeCheckedAsync();
        await Expect(onboarding.SignUpOption(OnboardingPage.AsPrivatePerson)).Not.ToBeCheckedAsync();
        await Expect(onboarding.AgeCheckbox).Not.ToBeCheckedAsync();

        await Step(2, "Fill \"Organization\" and \"First project\" with the generated names and click \"Create and continue\"");

        // The focus goes to the question's first answer.
        await onboarding.OrganizationField.FillAsync(model.Organization);
        await onboarding.ProjectField.FillAsync(model.Project);
        await onboarding.SubmitAsync();
        await Expect(onboarding.FieldError(OnboardingPage.MissingSignUpError)).ToBeVisibleAsync();
        await Expect(onboarding.FieldError(OnboardingPage.MissingAgeError)).ToBeVisibleAsync();
        await Expect(onboarding.SignUpOption(OnboardingPage.AsBusiness)).ToBeFocusedAsync();
        await app.ExpectAtAsync(created.Onboarding);
        await ExpectNoAccountCreatedAsync();

        await Step(3, "Choose \"As a business\" and click \"Create and continue\"");
        await onboarding.ChooseSignUpAsync(model.SignUpAs);
        await onboarding.SubmitAsync();
        await Expect(onboarding.FieldError(OnboardingPage.MissingSignUpError)).ToBeHiddenAsync();
        await Expect(onboarding.FieldError(OnboardingPage.MissingAgeError)).ToBeVisibleAsync();
        await Expect(onboarding.AgeCheckbox).ToBeFocusedAsync();
        await app.ExpectAtAsync(created.Onboarding);
        await ExpectNoAccountCreatedAsync();

        await Step(4, "Check \"I am at least 18 years old.\" and click \"Create and continue\"");
        await onboarding.ConfirmAgeAsync();
        await onboarding.SubmitAsync();
        await app.ExpectAtAsync(created.Annotations);
    }

    // ACC-SGN-16: A new user signs up as a private person, with the Customer License Agreement and the Privacy Policy
    // and without the Data Processing Agreement.
    // Without an answer the line under the organization form names the CLA alone; answered as a private person, it adds
    // that the Privacy Policy says how personal data is handled, and links the two, without the DPA. The account is
    // created with the CLA's version, as a private person, at least 18, and no DPA version; the Account page says so,
    // with the one acceptance and "Switch to business". The answer and the names come from the JSON model
    // (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(PrivateSignUps))]
    [TestCase(517)]
    [MockOnly("the new-user scenario, a signed-in user without an account")]
    public async Task Onboarding_PrivatePerson_AcceptsLicenseWithoutDataProcessing(SignUpModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("org", PlatformData.OrganizationKey());
        Placeholders.Set("prj", PlatformData.ProjectKey());
        var model = Fill(declared);
        var created = new AppRoutes(model.Organization, model.Project, AppRoutes.DefaultView);
        await InstallRequestRecorderAsync();

        await Step(1, "Open /onboarding?step=organization with the \"new-user\" scenario");

        // Not PlatformTest.App: its first navigation would add the default scenario.
        var app = new App(Page, "new-user");
        var onboarding = new OnboardingPage(app, created);
        await onboarding.OpenAsync("organization");
        await Expect(onboarding.Agreements).ToHaveTextAsync(OnboardingPage.AgreementsNoAnswerText);

        await Step(2, "Choose \"As a private person\" and check \"I am at least 18 years old.\"");
        await onboarding.AnswerAsync(model.SignUpAs);
        await Expect(onboarding.Agreements).ToHaveTextAsync(OnboardingPage.AgreementsPrivatePersonText);
        await onboarding.ExpectLinksAsync(
            ("Customer License Agreement", "https://42for.software/legal/customer-license-agreement"),
            ("Privacy Policy", "https://42for.software/legal/privacy-policy"));

        await Step(3, "Fill \"Organization\" and \"First project\" with the generated names and click \"Create and continue\"");
        await onboarding.CreateAsync(model.Organization, model.Project);
        await app.ExpectAtAsync(created.Annotations);

        // The router opened the project, so the record of the page load holds the creation.
        await Verify("the one request that creates the account has SignedUpAs Consumer, AgeConfirmed true, CustomerLicenseVersion 0.1 and no DataProcessingVersion", async () =>
        {
            var requests = (await RecordedRequestsAsync()).Where(IsAccountCreate).ToList();
            await Assert.That(requests.Count).IsEqualTo(1);
            using var body = JsonDocument.Parse(requests[0].Body ?? "{}");
            var sent = body.RootElement;
            await Assert.That(sent.GetProperty("CustomerLicenseVersion").GetString()).IsEqualTo("0.1");
            await Assert.That(sent.GetProperty("SignedUpAs").GetString()).IsEqualTo("Consumer");
            await Assert.That(sent.GetProperty("AgeConfirmed").GetBoolean()).IsTrue();
            var withDataProcessing = sent.TryGetProperty("DataProcessingVersion", out var dataProcessing)
                && dataProcessing.ValueKind != JsonValueKind.Null;
            await Assert.That(withDataProcessing).IsFalse();
        });

        await Step(4, "Open /account");
        var account = new AccountPage(app, created);
        await account.OpenAsync();
        await Expect(account.SignedUpLine).ToHaveTextAsync(AccountPage.SignedUpAsPrivatePersonText);
        await Expect(account.Acceptances).ToHaveCountAsync(1);
        await ExpectAcceptanceAsync(
            account.Acceptances.Nth(0),
            "Customer License Agreement 0.1 as a private person",
            "when you created your organization");
        await Expect(account.SwitchToBusinessButton).ToBeVisibleAsync();
    }

    // The request that creates the account (POST …/v1/access/account), the end of the wizard with an organization.
    private static bool IsAccountCreate(RecordedRequest request)
    {
        return request.Method == "POST" && request.Path.EndsWith("/access/account", StringComparison.Ordinal);
    }

    // The page sent no such request since its load, so the wizard ended nothing.
    private Task ExpectNoAccountCreatedAsync()
    {
        return Verify("no request created an account", () => ExpectNoRequestAsync(IsAccountCreate, "the creation of the account"));
    }
}
