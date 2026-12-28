namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The model of MonitorTests.MonitorUsage_ChangeRange_ShowsReportOfRange in MonitorTests.json: the whole month that the
// report shows, counted back from this month in UTC, and how many days before its "From" the refused "To" lies.
public sealed record UsageRangeModel(int MonthsAgo, int DaysBeforeFrom);
