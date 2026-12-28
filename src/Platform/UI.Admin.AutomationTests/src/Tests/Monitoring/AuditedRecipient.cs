namespace _42.Platform.UI.Admin.AutomationTests.Tests.Monitoring;

// The HYOK recipient of AuditedProjectModel: its name, its id, and the size in bits of the RSA key that the test generates
// for it, at least 3072. The settings show the size; the mock shows 3072 for every PEM, so another size fits a deployed
// target only.
public sealed record AuditedRecipient(string Name, string Id, int KeyBits);
