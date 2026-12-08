using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace _42.Platform.UI.Admin.AutomationTests.Pages;

// The page of a deleted organization, project or view (DeletedTargetPanel.vue, 424-390), which the layout shows instead
// of the page of any route into it (a deep link, a reload) and instead of "You have no access here": the heading "The
// organization <org> was deleted", "The project <org>.<project> was deleted" or "The view <view> of <org>.<project> was
// deleted", and a summary "Deleted on <date> by <who>, restorable until <date>." ("…, purged on <date>." once purged;
// "Its purge has started; it can no longer be restored." while purging), followed by who may restore it for a member
// who may not. "Restore" (the caller may restore it now; it opens the route's page again) and "Delete now" (the dialog
// "Delete <name> now?") are for those who may; "Views of the project" for a view; "Your organizations" always. The
// navbar's title "Deleted" is hidden below 2xl, so the heading is the sign the page is there.
public sealed partial class DeletedTargetPage(App app)
{
    // The heading of the page, whichever target it shows.
    public ILocator AnyHeading => app.Page.GetByRole(AriaRole.Heading, new() { NameRegex = DeletedTitle() });

    // The summary under the heading (the paragraph after it).
    public ILocator Summary => AnyHeading.Locator("xpath=following-sibling::p[1]");

    public ILocator RestoreButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Restore", Exact = true });

    public ILocator DeleteNowButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Delete now", Exact = true });

    public ILocator ViewsOfTheProjectLink => app.Page.GetByRole(AriaRole.Link, new() { Name = "Views of the project", Exact = true });

    public ILocator YourOrganizationsLink => app.Page.GetByRole(AriaRole.Link, new() { Name = "Your organizations", Exact = true });

    // "Deleted on <date> by <who>, restorable until <date>." (the dates in the user's or the project's format).
    public static Regex RestorableSummary { get; } = new(@"^Deleted on .+ by .+, restorable until .+\.$");

    // "Deleted on <date> by <who>, purged on <date>."
    public static Regex PurgedSummary { get; } = new(@"^Deleted on .+ by .+, purged on .+\.$");

    public ILocator OrganizationHeading(string organization)
    {
        return Heading($"The organization {organization} was deleted");
    }

    public ILocator ProjectHeading(AppRoutes routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        return Heading($"The project {routes.Organization}.{routes.Project} was deleted");
    }

    public ILocator ViewHeading(AppRoutes routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        return Heading($"The view {routes.View} of {routes.Organization}.{routes.Project} was deleted");
    }

    private ILocator Heading(string title)
    {
        return app.Page.GetByRole(AriaRole.Heading, new() { Name = title, Exact = true });
    }

    [GeneratedRegex(@"^The (organization|project|view) .+ was deleted$")]
    private static partial Regex DeletedTitle();
}
