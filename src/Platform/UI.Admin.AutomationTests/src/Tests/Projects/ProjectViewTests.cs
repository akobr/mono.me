using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// Views: the Views page of a project: New view in a disposable project, the href of the Compare link and opening a
// view from the list, registering the discovered default view and editing its description, the validation of New
// view, and the actions that Readers and Contributors see.
[Area(Area.Projects)]
public sealed partial class ProjectViewTests : PlatformTest
{
    // The model of Views_Create_LinksCompareAndOpensView (JsonModels).
    public static IEnumerable<TestDataRow<DescribedViewModel>> NewViews()
        => JsonModels.Read<DescribedViewModel>(typeof(ProjectViewTests), nameof(Views_Create_LinksCompareAndOpensView));

    // The model of Views_RegisterDefault_EditsDescription (JsonModels).
    public static IEnumerable<TestDataRow<DescribedViewModel>> RegisteredViews()
        => JsonModels.Read<DescribedViewModel>(typeof(ProjectViewTests), nameof(Views_RegisterDefault_EditsDescription));

    // The model of Views_CreateInvalid_ShowsNameErrors (JsonModels).
    public static IEnumerable<TestDataRow<InvalidViewModel>> InvalidViews()
        => JsonModels.Read<InvalidViewModel>(typeof(ProjectViewTests), nameof(Views_CreateInvalid_ShowsNameErrors));

    // ORG-VEW-01: New view creates a view that Compare links to and the list opens.
    // In a new project the default view is the only one, so its Compare is disabled and its tooltip says there is
    // nothing to compare with. New view creates a registered view with its description; the default row's tooltip then
    // says the other views are compared with it, the new view's Compare links to Compare views of the default view
    // with ?to=<view> (opening it belongs to Modeling, MOD-CMP-01), and the view's link opens its empty annotations.
    // The view and its description come from the JSON model (ProjectViewTests.json).
    [Test]
    [MethodDataSource(nameof(NewViews))]
    [TestCase(31)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Views_Create_LinksCompareAndOpensView(DescribedViewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("v", PlatformData.ViewName());
        Placeholders.Set("description", PlatformData.Description(120));
        var (view, description) = Fill(declared);

        var views = new ViewsPage(App, project);

        await Step(1, "Open the Views page of the new project");
        await views.OpenAsync();
        var defaultCompare = views.ViewCompareLink(AppRoutes.DefaultView);
        await Expect(views.ViewProductionBadge(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await views.ExpectCompareDisabledAsync(AppRoutes.DefaultView);
        await Expect(views.NewViewButton).ToBeVisibleAsync();

        await Step(2, "Hover \"Compare\" of \"default\"");
        if (!App.IsPhone)
        {
            await views.HoverCompareAsync(AppRoutes.DefaultView);
            await Expect(defaultCompare).ToHaveAccessibleDescriptionAsync(ViewsPage.NoOtherViewHint);
            await views.LeaveCompareAsync(AppRoutes.DefaultView);
        }

        await Step(3, "Click \"New view\"");
        await views.NewViewButton.ClickAsync();
        await Expect(views.NewViewDialog).ToBeVisibleAsync();
        await Expect(views.NewViewMessage("A view is a separate catalog of annotations and configurations in the project.")).ToBeVisibleAsync();
        await Expect(views.NewViewName).ToBeVisibleAsync();
        await Expect(views.NewViewDescription).ToBeVisibleAsync();

        await Step(4, "Fill \"Name\" and \"Description\"; click \"Create view\"");
        await views.NewViewName.FillAsync(view);
        await views.NewViewDescription.FillAsync(description);
        await views.CreateViewButton.ClickAsync();
        await Expect(App.Toast($"View {view} created")).ToBeVisibleAsync();
        await Expect(views.NewViewDialog).ToBeHiddenAsync();
        await Expect(views.ViewRow(view)).ToContainTextAsync(description);
        await Expect(views.ViewEditButton(view)).ToBeVisibleAsync();
        await Expect(views.ViewProductionBadge(view)).ToHaveCountAsync(0);

        await Step(5, "Hover \"Compare\" of \"default\" again");

        // The hint follows the list, which is fetched again after the toast; Expect waits for it.
        if (!App.IsPhone)
        {
            await views.HoverCompareAsync(AppRoutes.DefaultView);
            await Expect(defaultCompare).ToBeDisabledAsync();
            await Expect(defaultCompare).ToHaveAccessibleDescriptionAsync(ViewsPage.OtherViewsHint);
            await views.LeaveCompareAsync(AppRoutes.DefaultView);
        }

        await Step(6, "Check \"Compare\" of the new view without clicking it");

        // Only the href: Compare views itself belongs to Modeling.
        await Expect(views.ViewCompareLink(view)).ToBeEnabledAsync();
        await Expect(views.ViewCompareLink(view)).ToHaveAttributeAsync("href", views.CompareHref(view));

        await Step(7, "Click the new view's link");
        var created = project with { View = view };
        await views.View(view).ClickAsync();
        await App.ExpectAtAsync(created.Annotations);
        await Expect(new AnnotationsPage(App, created).EmptyState).ToBeVisibleAsync();
    }

    // ORG-VEW-02: Register the discovered default view and edit its description.
    // A new project's default view is not registered (on the mock and on the real API), so it is listed as
    // "discovered" with Register. Register makes it a registered view with Edit; Edit saves a description, which stays
    // after a reload, and saving an empty description removes it again. The view and its description come from the JSON
    // model (ProjectViewTests.json).
    [Test]
    [MethodDataSource(nameof(RegisteredViews))]
    [TestCase(34)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Views_RegisterDefault_EditsDescription(DescribedViewModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("description", PlatformData.Description(120));
        var (view, description) = Fill(declared);

        var views = new ViewsPage(App, project);

        await Step(1, "Open the Views page of the new project");
        await views.OpenAsync();
        await Expect(views.ViewProductionBadge(view)).ToBeVisibleAsync();
        await Expect(views.ViewDiscoveredBadge(view)).ToBeVisibleAsync();
        await Expect(views.ViewRegisterButton(view)).ToBeVisibleAsync();
        await Expect(views.ViewEditButton(view)).ToHaveCountAsync(0);

        await Step(2, "Click \"Register\"");
        await views.ViewRegisterButton(view).ClickAsync();
        await Expect(App.Toast($"View {view} registered")).ToBeVisibleAsync();
        await Expect(views.ViewDiscoveredBadge(view)).ToHaveCountAsync(0);
        await Expect(views.ViewEditButton(view)).ToBeVisibleAsync();

        await Step(3, "Click \"Edit\"");
        await views.ViewEditButton(view).ClickAsync();
        await Expect(views.EditViewDialog(view)).ToBeVisibleAsync();
        await Expect(views.EditViewDescription(view)).ToBeVisibleAsync();

        await Step(4, "Type a description and click \"Save\"");
        await views.EditViewDescription(view).FillAsync(description);
        await views.EditViewSaveButton(view).ClickAsync();
        await Expect(App.Toast("Description saved")).ToBeVisibleAsync();
        await Expect(views.EditViewDialog(view)).ToBeHiddenAsync();
        await Expect(views.ViewRow(view)).ToContainTextAsync(description);

        await Step(5, "Reload the page");

        // The reload also ends the first "Description saved", so the toast of the second save is its own.
        await Page.ReloadAsync();
        await App.WaitForReadyAsync();
        await Expect(views.ViewRow(view)).ToContainTextAsync(description);
        await Expect(views.ViewEditButton(view)).ToBeVisibleAsync();
        await Expect(views.ViewDiscoveredBadge(view)).ToHaveCountAsync(0);

        await Step(6, "Click \"Edit\", clear \"Description\" and click \"Save\"");

        // The API stores no description, the mock an empty one: either way the row no longer shows it.
        await views.SaveViewDescriptionAsync(view, string.Empty);
        await Expect(App.Toast("Description saved")).ToBeVisibleAsync();
        await Expect(views.ViewRow(view)).Not.ToContainTextAsync(description);
    }

    // ORG-VEW-03: New view validates the name and rejects an existing view.
    // The client shows the first error under Name after each submit: the empty name, a name against the pattern and a
    // reserved view name. "default" passes the client, and the API refuses it as an existing view, shown under Name
    // without a toast. Nothing is created, so the target project lists the same views after Cancel. The names come from
    // the JSON model (ProjectViewTests.json).
    [Test]
    [MethodDataSource(nameof(InvalidViews))]
    [TestCase(36)]
    [UserRole(Role.Admin)]
    public async Task Views_CreateInvalid_ShowsNameErrors(InvalidViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var views = new ViewsPage(App, Routes);

        await Step(1, "Open the Views page and note the listed views");
        await views.OpenAsync();
        await Expect(views.ViewProductionBadge(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await Expect(views.NewViewButton).ToBeVisibleAsync();
        var listed = await views.ListedAsync();

        await Step(2, "Click \"New view\", then \"Create view\" with the fields empty");
        await views.NewViewButton.ClickAsync();
        await Expect(views.NewViewDialog).ToBeVisibleAsync();
        await views.CreateViewButton.ClickAsync();
        await Expect(views.NewViewName).ToHaveAccessibleDescriptionAsync("Enter a view name.");

        await Step(3, "Fill \"Name\" with \"Bad Name\" and click \"Create view\"");
        await views.NewViewName.FillAsync(model.MalformedName);
        await views.CreateViewButton.ClickAsync();
        await Expect(views.NewViewName).ToHaveAccessibleDescriptionAsync(NameRules.PatternMessage);

        await Step(4, "Fill \"Name\" with \"members\" and click \"Create view\"");
        await views.NewViewName.FillAsync(model.ReservedName);
        await views.CreateViewButton.ClickAsync();
        await Expect(views.NewViewName).ToHaveAccessibleDescriptionAsync("This view name is reserved.");

        await Step(5, "Fill \"Name\" with \"default\" and click \"Create view\"");

        // The default view always exists: the API answers 409 ViewExists.
        await views.NewViewName.FillAsync(model.ExistingName);
        await views.CreateViewButton.ClickAsync();
        await Expect(views.NewViewName).ToHaveAccessibleDescriptionAsync("A view with this name already exists.");
        await Expect(App.Notifications.GetByText(ViewCreatedToast())).ToHaveCountAsync(0);
        await Expect(views.NewViewDialog).ToBeVisibleAsync();

        await Step(6, "Click \"Cancel\"");
        await views.NewViewCancelButton.ClickAsync();
        await Expect(views.NewViewDialog).ToBeHiddenAsync();
        await Expect(views.View(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await Assert.That(string.Join(", ", await views.ListedAsync())).IsEqualTo(string.Join(", ", listed));
    }

    // ORG-VEW-04: A Reader lists the views and compares them, without managing actions.
    // Compare views is a tab of Modeling, which a Reader browses read-only, and only Administrators manage views: a
    // Reader gets Compare in every row (disabled in the default view's own, else a link to Compare views of the
    // default view with ?to=<view>) and no New view, Register or Edit, and a view's link still opens its annotations.
    [Test]
    [TestCase(37)]
    [NoInputModel("It only opens Views as a Reader, looks at the rows and follows the link of the default view.")]
    [UserRole(Role.Reader)]
    public async Task Views_Reader_ListsWithoutManagingActions()
    {
        var views = new ViewsPage(App, Routes);

        await Step(1, "Open the Views page of the Reader project");
        await views.OpenAsync();
        await Expect(views.ViewProductionBadge(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await views.ExpectCompareDisabledAsync(AppRoutes.DefaultView);

        await Step(2, "Check the page actions and the rows");

        // Compare in every row, which also proves that the list the absence checks look in is there.
        await Expect(views.ViewList).ToBeVisibleAsync();
        var listed = await views.ListedAsync();
        await Expect(views.CompareLinks).ToHaveCountAsync(listed.Count);
        await Expect(views.NewViewButton).ToHaveCountAsync(0);
        await Expect(views.RegisterButtons).ToHaveCountAsync(0);
        await Expect(views.EditButtons).ToHaveCountAsync(0);

        foreach (var view in listed.Where(view => !string.Equals(view, AppRoutes.DefaultView, StringComparison.Ordinal)))
        {
            await Expect(views.ViewCompareLink(view)).ToBeEnabledAsync();
            await Expect(views.ViewCompareLink(view)).ToHaveAttributeAsync("href", views.CompareHref(view));
        }

        await Step(3, "Click the link \"default\"");
        await views.View(AppRoutes.DefaultView).ClickAsync();
        await App.ExpectAtAsync((Routes with { View = AppRoutes.DefaultView }).Annotations);
    }

    // ORG-VEW-05: A Contributor compares views but cannot create, register or edit them.
    // A Contributor gets Compare in every row (disabled in the default view's own) and no New view, Register or Edit.
    // Every other view's Compare links to Compare views of the default view with ?to=<view>, and the default row's
    // tooltip follows whether another view is listed (the mock lists only default).
    [Test]
    [TestCase(38)]
    [NoInputModel("It only opens Views as a Contributor and looks at the rows and their Compare links.")]
    [UserRole(Role.Contributor)]
    public async Task Views_Contributor_ComparesWithoutManaging()
    {
        var views = new ViewsPage(App, Routes);

        await Step(1, "Open the Views page of the Contributor project");
        await views.OpenAsync();
        var defaultCompare = views.ViewCompareLink(AppRoutes.DefaultView);
        await Expect(views.ViewProductionBadge(AppRoutes.DefaultView)).ToBeVisibleAsync();
        await views.ExpectCompareDisabledAsync(AppRoutes.DefaultView);

        await Step(2, "Check the page actions and the rows");

        // Compare in every row, which also proves that the list the absence checks look in is there.
        await Expect(views.ViewList).ToBeVisibleAsync();
        var listed = await views.ListedAsync();
        await Expect(views.CompareLinks).ToHaveCountAsync(listed.Count);
        await Expect(views.NewViewButton).ToHaveCountAsync(0);
        await Expect(views.RegisterButtons).ToHaveCountAsync(0);
        await Expect(views.EditButtons).ToHaveCountAsync(0);

        await Step(3, "Check the \"Compare\" of every other listed view");
        foreach (var view in listed.Where(view => !string.Equals(view, AppRoutes.DefaultView, StringComparison.Ordinal)))
        {
            await Expect(views.ViewCompareLink(view)).ToBeEnabledAsync();
            await Expect(views.ViewCompareLink(view)).ToHaveAttributeAsync("href", views.CompareHref(view));
        }

        await Step(4, "Hover \"Compare\" of \"default\"");
        if (!App.IsPhone)
        {
            await views.HoverCompareAsync(AppRoutes.DefaultView);
            await Expect(defaultCompare).ToHaveAccessibleDescriptionAsync(listed.Count > 1 ? ViewsPage.OtherViewsHint : ViewsPage.NoOtherViewHint);
        }
    }

    [GeneratedRegex("^View .+ created$")]
    private static partial Regex ViewCreatedToast();
}
