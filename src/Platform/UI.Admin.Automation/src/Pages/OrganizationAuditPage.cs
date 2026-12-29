using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// /<organization>/audit (pages/[org]/audit.vue with components/access/AccessAuditTrail.vue, 424-263), "Audit" of the
// organization in the navigation, for its Owners and Administrators: every change of the access to the organization and
// its projects, newest first. Below the filters is the table with the columns Time, Action (in words, such as "Write
// consent given"), Project (its name, or "Organization"), Target (what the change was about: its name, if any, and its
// id), Change (the value before and after; a write consent's only as "until <date and time>"), Actor and Correlation. It
// is another page than Monitor's Audit tab (AuditTrail), which has a project's secret events.
public sealed partial class OrganizationAuditPage(App app, AppRoutes routes)
{
    // The columns of the table, in their order (Cell(row, column)).
    public const int TimeColumn = 0;
    public const int ActionColumn = 1;
    public const int ProjectColumn = 2;
    public const int TargetColumn = 3;
    public const int ChangeColumn = 4;
    public const int ActorColumn = 5;
    public const int CorrelationColumn = 6;

    public ILocator TargetFilter => app.Page.GetByRole(AriaRole.Textbox, new() { Name = "Target filter", Exact = true });

    // The records, newest first.
    public ILocator Rows => app.Page.GetByRole(AriaRole.Table).Locator("tbody tr");

    // A cell of a record's row by its column (TimeColumn … CorrelationColumn).
    public static ILocator Cell(ILocator row, int column)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, CorrelationColumn);

        return row.GetByRole(AriaRole.Cell).Nth(column);
    }

    // The records of an action, by its exact words ("Write consent revoked").
    public ILocator RowsOf(string action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        return Rows.Filter(new() { Has = app.Page.GetByText(action, new() { Exact = true }) });
    }

    // Opens the page, a page load (the filters start empty), and waits for its toolbar.
    public async Task OpenAsync()
    {
        await app.GotoAsync(routes.OrganizationAudit);
        await app.WaitForReadyAsync();
        await Expect(TargetFilter).ToBeVisibleAsync();
    }
}
