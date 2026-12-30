namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineCertificateTests.Certificates_CertificateMachine_DownloadsPfx in MachineCertificateTests.json: the
// credential kind that the test enables in the project's machine policy and gives to the machine, by its API name, and the
// default certificate lifetime that it saves with it. New machine must show this one, so it is not the built-in default.
public sealed record CertificateMachineModel(string CredentialKind, int CertificateLifetimeDays)
{
    public int CertificateLifetimeDays { get; } = ModelValue.Require(
        CertificateLifetimeDays,
        CertificateLifetimeDays is >= 1 and <= 999 and not 365,
        "must be 1 to 999, because the fields group the digits of a larger number, but not 365, the built-in default");
}
