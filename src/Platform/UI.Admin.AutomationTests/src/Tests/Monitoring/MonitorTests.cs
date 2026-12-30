using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// Monitor Page: the Monitor of a project with its tabs Usage (the default) and Audit (?tab=audit), who may see it, the
// usage report's date range, and the old /usage and /audit links. Nothing is created, and no meter value is asserted:
// the values depend on the project and, on a deployed target, on the aggregation.
[Area(Area.Monitoring)]
public sealed partial class MonitorTests : PlatformTest
{
    // The model of Monitor_SwitchTabs_ShowsUsageAndAudit (JsonModels).
    public static IEnumerable<TestDataRow<AuditKeyFilterModel>> KeyFilters()
        => JsonModels.Read<AuditKeyFilterModel>(typeof(MonitorTests), nameof(Monitor_SwitchTabs_ShowsUsageAndAudit));

    // The model of MonitorUsage_ChangeRange_ShowsReportOfRange (JsonModels).
    public static IEnumerable<TestDataRow<UsageRangeModel>> UsageRanges()
        => JsonModels.Read<UsageRangeModel>(typeof(MonitorTests), nameof(MonitorUsage_ChangeRange_ShowsReportOfRange));

    // The model of Monitor_OpenOldLinks_OpensTheirTabs (JsonModels).
    public static IEnumerable<TestDataRow<UnknownTabModel>> UnknownTabs()
        => JsonModels.Read<UnknownTabModel>(typeof(MonitorTests), nameof(Monitor_OpenOldLinks_OpensTheirTabs));

    // MON-PAG-01: Monitor opens on Usage and switches to Audit through the tabs.
    // Monitor opens on Usage without a tab in the URL, with this month's report (From the first day of the month, To
    // today, in UTC); the tab Audit adds ?tab=audit and shows the audit's filters, its counter and its events or the
    // empty state, and stays selected after a reload, which clears a typed Key filter; the tab Usage drops ?tab= again.
    // The typed key comes from the JSON model (MonitorTests.json).
    [Test]
    [MethodDataSource(nameof(KeyFilters))]
    [Elementary]
    [TestCase(7)]
    [UserRole(Role.Admin)]
    public async Task Monitor_SwitchTabs_ShowsUsageAndAudit(AuditKeyFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.KeyValueKey());
        var model = Fill(declared);

        await Step(1, "Open Monitor");

        // Read right before the navigation: near midnight UTC the page may already show the next day.
        var dates = UtcDates.Now();

        var monitor = new MonitorPage(App, Routes);
        await monitor.OpenAsync();
        await App.ExpectAtAsync(Routes.Monitor());
        await App.ExpectQueryAsync("tab", null);

        await Step(2, "Look at the Usage tab");
        var usage = monitor.Usage;
        var (from, to) = await ExpectCurrentMonthAsync(usage, dates);
        await Expect(usage.TotalsHeading(from, to)).ToBeVisibleAsync();
        await Expect(usage.ChargesHeading).ToBeVisibleAsync();
        await Expect(usage.PerDayHeading).ToBeVisibleAsync();

        await Step(3, "Click the tab \"Audit\"");
        await monitor.SelectAuditAsync();
        var audit = monitor.Audit;
        await Expect(audit.ViewFilter).ToBeVisibleAsync();
        await Expect(audit.KeyFilter).ToBeVisibleAsync();
        await Expect(audit.OperationFilter).ToContainTextAsync(AuditTrail.EveryOperation);
        await Expect(audit.From).ToHaveValueAsync(string.Empty);
        await Expect(audit.To).ToHaveValueAsync(string.Empty);
        await Expect(audit.Table.Or(audit.NoEvents)).ToBeVisibleAsync();
        await Expect(audit.Counter).ToBeVisibleAsync();

        await Step(4, "Type a key without events into \"Key filter\"");

        // A key without events in Key filter, so that the reload has a filter to clear.
        await audit.KeyFilter.FillAsync(model.KeyFilter);
        await Expect(audit.NoEvents).ToBeVisibleAsync();
        await Expect(audit.Counter).ToHaveTextAsync(AuditTrail.CounterOf(0));

        await Step(5, "Reload the page");
        await Page.ReloadAsync();
        await App.WaitForReadyAsync();
        await monitor.ExpectSelectedAsync(MonitorPage.AuditTabName);
        await Expect(audit.KeyFilter).ToBeVisibleAsync();
        await Expect(audit.KeyFilter).ToHaveValueAsync(string.Empty);

        await Step(6, "Click the tab \"Usage\"");
        await monitor.SelectUsageAsync();
        await Expect(usage.ChargesHeading).ToBeVisibleAsync();
    }

    // MON-PAG-02: Monitor is for Administrators only.
    // A Reader of the project gets "Administrators only" on Monitor, without the tabs or the usage's date inputs, and
    // the old link /audit leads to the same empty state at monitor?tab=audit, without the audit's filters.
    [Test]
    [TestCase(9)]
    [NoInputModel("It only opens Monitor and the old link of Audit as a Reader and looks at the empty state.")]
    [UserRole(Role.Reader)]
    public async Task Monitor_OpenAsReader_ShowsAdministratorsOnly()
    {
        var monitor = new MonitorPage(App, Routes);

        await Step(1, "Open Monitor");
        await App.GotoAsync(Routes.Monitor());
        await App.WaitForReadyAsync();
        await Expect(monitor.AdministratorsOnly).ToBeVisibleAsync();
        await Expect(monitor.AdministratorsOnlyText).ToBeVisibleAsync();

        // Only once the empty state shows, so the absence cannot pass on a page that has not rendered yet.
        await Expect(monitor.Tabs).ToHaveCountAsync(0);
        await Expect(monitor.Usage.From).ToHaveCountAsync(0);

        await Step(2, "Open the old link of Audit");
        await App.GotoAsync(Routes.OldProjectPage("audit"));
        await App.ExpectAtAsync(Routes.Monitor());
        await App.ExpectQueryAsync("tab", "audit");
        await App.WaitForReadyAsync();
        await Expect(monitor.AdministratorsOnly).ToBeVisibleAsync();
        await Expect(monitor.Audit.KeyFilter).ToHaveCountAsync(0);
    }

    // MON-PAG-03: The usage report follows the chosen date range and refuses a reversed one.
    // The report of the previous calendar month (From its first day, To its last) is titled with that range and shows
    // meters or "No usage recorded in this range.", a chart of at most that month's days within the range or "No days
    // with data.", and dollar charges or the note that no prices are configured; a To before From is refused with an
    // error alert and Retry instead of the report, and the range's report is back once To is valid again. The month and
    // the refused To come from the JSON model (MonitorTests.json).
    [Test]
    [MethodDataSource(nameof(UsageRanges))]
    [TestCase(10)]
    [UserRole(Role.Admin)]
    public async Task MonitorUsage_ChangeRange_ShowsReportOfRange(UsageRangeModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var dates = UtcDates.Now();
        var first = dates.FirstOfMonth.AddMonths(-model.MonthsAgo);
        var last = first.AddMonths(1).AddDays(-1);
        var (from, to, before) = (UtcDates.Iso(first), UtcDates.Iso(last), UtcDates.Iso(first.AddDays(-model.DaysBeforeFrom)));

        var monitor = new MonitorPage(App, Routes);

        await Step(1, "Open Monitor");
        await monitor.OpenAsync();
        var usage = monitor.Usage;
        var (monthFrom, today) = await ExpectCurrentMonthAsync(usage, dates);
        await Expect(usage.TotalsHeading(monthFrom, today)).ToBeVisibleAsync();

        await Step(2, "Fill \"From\" and \"To\" with the previous month");
        await usage.SetRangeAsync(from, to);

        await Step(3, "Look at the totals card");

        // Branch on what the report shows, never on the target: the meters are not under the test's control.
        await Expect(usage.MeterLabels.First.Or(usage.NoUsage)).ToBeVisibleAsync();
        if (!await usage.NoUsage.IsVisibleAsync())
        {
            var meters = await usage.MeterLabels.CountAsync();
            await Expect(usage.MeterValues).ToHaveCountAsync(meters);
            for (var index = 0; index < meters; index++)
            {
                await Expect(usage.MeterLabels.Nth(index)).Not.ToBeEmptyAsync();
                await Expect(usage.MeterValues.Nth(index)).ToHaveTextAsync(MeterNumber());
            }
        }

        await Step(4, "Look at \"Per day\"");
        await Expect(usage.Chart.Or(usage.NoDays)).ToBeVisibleAsync();
        if (await usage.Chart.IsVisibleAsync())
        {
            var days = await usage.ChartDaysAsync();
            var daysOfMonth = DateTime.DaysInMonth(first.Year, first.Month);
            await Verify($"the chart's number of days, {days}, is between 1 and the {daysOfMonth} of the month", async () =>
            {
                await Assert.That(days).IsGreaterThanOrEqualTo(1);
                await Assert.That(days).IsLessThanOrEqualTo(daysOfMonth);
            });

            await Expect(usage.ChartDates).ToHaveCountAsync(2);
            var firstDay = UtcDates.ParseIso(await usage.ChartDates.First.InnerTextAsync());
            var lastDay = UtcDates.ParseIso(await usage.ChartDates.Last.InnerTextAsync());
            await Verify($"the chart's dates, {UtcDates.Iso(firstDay)} and {UtcDates.Iso(lastDay)}, are within {from} to {to}", async () =>
            {
                await Assert.That(firstDay).IsGreaterThanOrEqualTo(first);
                await Assert.That(lastDay).IsGreaterThanOrEqualTo(firstDay);
                await Assert.That(lastDay).IsLessThanOrEqualTo(last);
            });
        }

        await Step(5, "Look at \"Estimated charges\"");
        await Expect(usage.ChargesTotal.Or(usage.NoPrices)).ToBeVisibleAsync();
        if (await usage.ChargesTotal.IsVisibleAsync())
        {
            await Expect(usage.ChargesNote).ToBeVisibleAsync();
            var amounts = await usage.ChargeAmounts.CountAsync();
            await Assert.That(amounts).IsGreaterThanOrEqualTo(2);
            for (var index = 0; index < amounts; index++)
            {
                await Expect(usage.ChargeAmounts.Nth(index)).ToHaveTextAsync(DollarAmount());
            }
        }

        await Step(6, "Fill \"To\" with the day before \"From\"");
        await usage.To.FillAsync(before);
        await Expect(usage.ErrorAlert).ToBeVisibleAsync();
        await Expect(usage.ErrorAlert).ToContainTextAsync(UsageReport.ReversedRangeMessage);
        await Expect(usage.RetryButton).ToBeVisibleAsync();
        await Expect(usage.AnyTotalsHeading).ToHaveCountAsync(0);

        await Step(7, "Fill \"To\" with the last day of the month again");
        await usage.To.FillAsync(to);
        await Expect(usage.TotalsHeading(from, to)).ToBeVisibleAsync();
        await Expect(usage.ErrorAlert).ToHaveCountAsync(0);
    }

    // MON-PAG-04: Old Usage and Audit links open the Monitor tabs.
    // The old link /usage opens Monitor on Usage without a tab, the old link /audit opens it on Audit (?tab=audit), and
    // an unknown tab opens Usage. The unknown tab comes from the JSON model (MonitorTests.json).
    [Test]
    [MethodDataSource(nameof(UnknownTabs))]
    [TestCase(11)]
    [UserRole(Role.Admin)]
    public async Task Monitor_OpenOldLinks_OpensTheirTabs(UnknownTabModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var monitor = new MonitorPage(App, Routes);

        await Step(1, "Open the old link of Usage");
        await App.GotoAsync(Routes.OldProjectPage("usage"));
        await App.ExpectAtAsync(Routes.Monitor());
        await App.ExpectQueryAsync("tab", null);
        await App.WaitForReadyAsync();
        await monitor.ExpectSelectedAsync(MonitorPage.UsageTabName);
        await Expect(monitor.Usage.ChargesHeading).ToBeVisibleAsync();

        await Step(2, "Open the old link of Audit");
        await App.GotoAsync(Routes.OldProjectPage("audit"));
        await App.ExpectAtAsync(Routes.Monitor());
        await App.ExpectQueryAsync("tab", "audit");
        await App.WaitForReadyAsync();
        await monitor.ExpectSelectedAsync(MonitorPage.AuditTabName);
        await Expect(monitor.Audit.KeyFilter).ToBeVisibleAsync();

        await Step(3, "Open Monitor with an unknown tab");

        // The page keeps an unknown tab in the query and shows Usage.
        await App.GotoAsync(Routes.Monitor(model.UnknownTab));
        await App.WaitForReadyAsync();
        await monitor.ExpectSelectedAsync(MonitorPage.UsageTabName);
        await Expect(monitor.Usage.ChargesHeading).ToBeVisibleAsync();
    }

    // The default range of the usage report: To is today in UTC, or tomorrow only when midnight UTC has passed since
    // the clock was read, and From the first day of To's month. Returns both as the inputs show them.
    private static async Task<(string From, string To)> ExpectCurrentMonthAsync(UsageReport usage, UtcDates dates)
    {
        var to = dates.Today;
        try
        {
            await Expect(usage.To).ToHaveValueAsync(UtcDates.Iso(to));
        }
        catch (PlaywrightException) when (UtcDates.Now().Today == dates.Tomorrow)
        {
            to = dates.Tomorrow;
            await Expect(usage.To).ToHaveValueAsync(UtcDates.Iso(to));
        }

        var from = UtcDates.Iso(new DateOnly(to.Year, to.Month, 1));
        await Expect(usage.From).ToHaveValueAsync(from);
        return (from, UtcDates.Iso(to));
    }

    // A meter's number as Intl.NumberFormat writes it (grouped, at most 2 decimals; the browser's locale).
    [GeneratedRegex(@"^\d[\d,.  ]*$")]
    private static partial Regex MeterNumber();

    // A charge in US dollars, e.g. "$0.10" or "$1,234.50".
    [GeneratedRegex(@"^\$\d[\d,]*(\.\d{2})?$")]
    private static partial Regex DollarAmount();
}
