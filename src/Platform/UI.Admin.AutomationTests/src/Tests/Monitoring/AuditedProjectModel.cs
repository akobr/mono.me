using _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The model of MonitorAuditTests.MonitorAudit_ProjectSecretChanges_AreRecorded in MonitorAuditTests.json: what the test
// adds to its disposable project, the secret and the HYOK recipient. That only federated machines get secrets stays in the
// code: the test looks for exactly this change in the audit.
public sealed record AuditedProjectModel(AuditedSecretModel Secret, RecipientEntry Recipient);
