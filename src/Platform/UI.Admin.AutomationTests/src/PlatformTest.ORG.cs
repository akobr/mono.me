using _42.Platform.UI.Admin.Automation.Access;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests;

// The helpers of the Organizations and Projects section for the deletion of organizations, projects and views
// (424-390): a disposable organization, the deletion and purge of the disposable projects and organizations of a test
// when it ends, and a fresh sign-in for the API's step-up.
//
// A delete, a restore and a purge need a sign-in within the API's step-up window (Auth:StepUp:MaxAge, 10 minutes by
// default), and a pool user's session keeps the time of its first sign-in of the run, so a test that deletes signs in
// afresh first (SignInRecentlyAsync). The cleanup of every other test with a disposable target may meet the step-up: it
// logs the target and leaves it to the maintenance purge (Tests/Maintenance, AutomationDataTests.PurgeDisposableTargets).
public abstract partial class PlatformTest
{
    // The disposable projects ("<org>.<project>") and organizations of the test, in the order it created them.
    private readonly List<string> disposableTargets = [];

    // What CleanUpAsync runs, once the test registered a disposable target. CleanUpAsync names nothing of it, so that a
    // change of the API helpers of the deletion concerns only the tests with a disposable target, not every test of the
    // suite (Narration/SourceGraph: every test reaches CleanUpAsync).
    private Func<Task>? deleteDisposableTargets;

    // A new organization with its first project for a test that deletes an organization (mode P, [DisposableProject]):
    // New organization on /orgs with the names of the test's model, else generated ones (PlatformData.OrganizationKey() and
    // ProjectKey()), as any pool user, who becomes the Owner of both. Returns once the toast "Organization <org> created"
    // showed and the project's annotations opened, with the routes of the first project in its default view. On a deployed
    // target the organization, with every project in it, is deleted and purged when the test ends.
    protected async Task<AppRoutes> CreateDisposableOrganizationAsync(string? description = null, string? organization = null, string? project = null)
    {
        organization ??= PlatformData.OrganizationKey();
        project ??= PlatformData.ProjectKey();
        var created = new AppRoutes(organization, project, AppRoutes.DefaultView);

        var organizations = new OrganizationsPage(App, AppRoutes.For(Target));
        await organizations.OpenAsync();
        await organizations.OpenNewOrganizationAsync();

        // before the create, as in CreateDisposableProjectAsync: a name that is not of this run creates nothing
        DeleteDisposableTargetAtCleanup(organization);
        await organizations.SubmitNewOrganizationAsync(organization, project, description);
        await Expect(App.Toast($"Organization {organization} created")).ToBeVisibleAsync();
        await App.ExpectAtAsync(created.Annotations);
        await new AnnotationsPage(App, created).WaitForCatalogAsync();

        Scope.Properties["disposableOrganization"] = organization;
        return created;
    }

    // The project ("<org>.<project>") or the organization (a key without a dot) is deleted and purged when the test ends,
    // on a deployed target: for a target the test created another way than CreateDisposableProjectAsync or
    // CreateDisposableOrganizationAsync, e.g. through New project or New organization as its case's own steps. Call it
    // before the create: it throws for a name that this run did not generate, such as a fixed one in a JSON model, also on
    // the mock. The cleanup finds a project that was never created gone; for such an organization the API answers 403, so the
    // cleanup fails, which is only a warning in the log, because the test that did not create it has failed already.
    protected void DeleteDisposableTargetAtCleanup(string key)
    {
        DisposableTargets.ThrowIfNotOfRun(key, PlatformData.RunSlug);
        disposableTargets.Add(key);
        deleteDisposableTargets = DeleteDisposableTargetsAsync;
    }

    // On a deployed target signs the leased user out and in again on the AuthKit hosted page, so the steps that follow
    // have the whole step-up window of the API for a delete, a restore and a purge; the page ends on the app, signed in.
    // Nothing on the mock, whose sign-in is always recent (its stale sign-in is off unless a test turns it on). Not a
    // step of a case: call it before the step that needs it.
    protected async Task SignInRecentlyAsync()
    {
        if (Target.IsMock)
        {
            return;
        }

        await new OrganizationsPage(App, AppRoutes.For(Target)).OpenAsync();
        await App.SignOutAsync();
        await new LoginPage(App).ContinueWithAuthKit.ClickAsync();
        await SignInOnHostedPageAsync();
    }

    // The same for another pool user in a context of its own (OpenBrowserAsync(user), which is not traced): signed out,
    // then signed in again through /login and the AuthKit hosted page (AuthKitSignIn). A deployed target only.
    protected async Task SignInRecentlyAsync(App app, TestUser user)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(user);

        await new OrganizationsPage(app, AppRoutes.For(Target)).OpenAsync();
        await app.SignOutAsync();
        await new AuthKitSignIn().SignInAsync(app.Page, user, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // Deletes and purges the disposable targets of the test (DeleteDisposableTargetsAsync); a derived class's override
    // calls it last, after its own cleanup inside them.
    protected override Task CleanUpAsync()
    {
        return deleteDisposableTargets?.Invoke() ?? Task.CompletedTask;
    }

    // A target the API keeps because it asks for a recent sign-in (StepUpRequired), or that gets no answer in time, is
    // logged and left to the maintenance purge; any other refusal fails the cleanup, once every target had its turn.
    private async Task DeleteDisposableTargetsAsync()
    {
        if (Target.IsMock)
        {
            return;
        }

        var api = new StorytellerApi(App, AppRoutes.For(Target), Context.APIRequest);
        await api.ConnectAsync();

        var refused = new List<string>();
        foreach (var key in Enumerable.Reverse(disposableTargets).Distinct(StringComparer.Ordinal))
        {
            DisposableTargetOutcome outcome;
            try
            {
                outcome = await DisposableTargets.DeleteAndPurgeAsync(api, key);
            }
            catch (HttpRequestException exception)
            {
                // The API refused it (StorytellerApi.SendAsync); the targets after it are still to delete.
                refused.Add($"{key}: {exception.Message}");
                continue;
            }

            switch (outcome.Result)
            {
                case DisposableTargetResult.Purging or DisposableTargetResult.Gone:
                    break;
                case DisposableTargetResult.StepUpRequired or DisposableTargetResult.NoAnswer:
                    Session.Logger.LogWarning(
                        "{Test}: the disposable target {Key} is left to the maintenance purge (PurgeDisposableTargets): {Detail}",
                        TestContext.Current?.Metadata.TestDetails.MethodName,
                        key,
                        outcome.Detail);
                    break;
                default:
                    refused.Add($"{key}: {outcome.Detail}");
                    break;
            }
        }

        if (refused.Count > 0)
        {
            throw new InvalidOperationException($"The API did not delete the disposable targets of the test:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", refused)}");
        }
    }
}
