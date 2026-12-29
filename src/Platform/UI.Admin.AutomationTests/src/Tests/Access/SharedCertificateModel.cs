namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineCertificateTests.Certificates_IssueSharedCertificate_DownloadsAndRevokes in
// MachineCertificateTests.json: the credential kind whose policy enables shared certificates, the label of the certificate,
// which also names its .pfx, and its lifetime in days.
public sealed record SharedCertificateModel(string CredentialKind, string Label, int LifetimeDays)
{
    public int LifetimeDays { get; } = ModelValue.Require(
        LifetimeDays,
        LifetimeDays is >= 1 and <= 30,
        "must be 1 to 30, because the list names the days that are left only up to 30");
}
