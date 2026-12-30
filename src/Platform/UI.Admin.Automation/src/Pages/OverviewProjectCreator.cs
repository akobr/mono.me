using _42.Platform.Automation.Shared.Steps;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// Creates a project on the organization overview, and waits for the toast, the app's own landing and its empty catalog.
// routes: the target's (AppRoutes.For); description: the one of "New project", none when null. After it the page is on
// the new project's annotations in its default view. The page objects take no token, so the token is checked once, at
// the start.
public sealed class OverviewProjectCreator(App app, AppRoutes routes, string? description = null) : IProjectCreator
{
    public async Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        cancellationToken.ThrowIfCancellationRequested();

        var inOrganization = routes with { Organization = organization };
        var created = inOrganization with { Project = project, View = AppRoutes.DefaultView };

        var overview = new OrganizationOverview(app, inOrganization);
        await overview.OpenAsync();
        await overview.CreateProjectAsync(project, description);
        await Expect(app.Toast($"Project {project} created")).ToBeVisibleAsync();
        await app.ExpectAtAsync(created.Annotations);
        var annotations = new AnnotationsPage(app, created);
        await annotations.WaitForCatalogAsync();
        await Expect(annotations.EmptyState).ToBeVisibleAsync();
    }
}
