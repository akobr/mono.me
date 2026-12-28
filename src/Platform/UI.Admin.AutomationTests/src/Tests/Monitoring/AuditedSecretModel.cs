namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The secret whose events an audit test looks for: its key, its value and its protection level by the level's label. It is
// the whole model of MonitorAuditTests.MonitorAudit_CreateAndRevealSecret_RecordsBothEvents in MonitorAuditTests.json, and
// a part of the models of the other two tests of the class.
public sealed record AuditedSecretModel(string Key, string Value, string Level);
