namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The model of MonitorTests.Monitor_OpenOldLinks_OpensTheirTabs in MonitorTests.json: the tab in the address of Monitor
// (?tab=…) that the page does not have.
public sealed record UnknownTabModel(string UnknownTab)
{
    public string UnknownTab { get; } = ModelValue.Require(UnknownTab, UnknownTab is not ("usage" or "audit"), "must not be a tab of Monitor, which opens as its own link");
}
