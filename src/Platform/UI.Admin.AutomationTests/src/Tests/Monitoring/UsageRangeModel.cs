namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The model of MonitorTests.MonitorUsage_ChangeRange_ShowsReportOfRange in MonitorTests.json: the whole month that the
// report shows, counted back from this month in UTC, and how many days before its "From" the refused "To" lies.
public sealed record UsageRangeModel(int MonthsAgo, int DaysBeforeFrom)
{
    public int MonthsAgo { get; } = ModelValue.Require(MonthsAgo, MonthsAgo >= 1, "must be at least 1, because the report starts with this month");

    public int DaysBeforeFrom { get; } = ModelValue.Require(DaysBeforeFrom, DaysBeforeFrom >= 1, "must be at least 1, or the range is valid");
}
