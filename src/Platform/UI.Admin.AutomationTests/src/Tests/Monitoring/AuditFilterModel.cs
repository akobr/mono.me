namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The model of MonitorAuditTests.MonitorAudit_ApplyFilters_NarrowsEvents in MonitorAuditTests.json: the secret that is
// created and revealed, the name of a view that does not exist for "View filter", and the days of the date filters "To" and
// "From", counted back from today in UTC (0 is today).
public sealed record AuditFilterModel(AuditedSecretModel Secret, string MissingView, int ToDaysAgo, int FromDaysAgo)
{
    public int ToDaysAgo { get; } = ModelValue.Require(ToDaysAgo, ToDaysAgo == 1, "must be 1: the events are from today, so only yesterday tests the edge of the day");

    public int FromDaysAgo { get; } = ModelValue.Require(FromDaysAgo, FromDaysAgo == 0, "must be 0: the events are from today, so only today tests the edge of the day");
}
