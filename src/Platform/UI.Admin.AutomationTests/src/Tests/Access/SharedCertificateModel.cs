namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineCertificateTests.Certificates_IssueSharedCertificate_DownloadsAndRevokes in
// MachineCertificateTests.json: the credential kind whose policy enables shared certificates, the label of the certificate,
// which also names its .pfx, and its lifetime in days.
public sealed record SharedCertificateModel(string CredentialKind, string Label, int LifetimeDays);
