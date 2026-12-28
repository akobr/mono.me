namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of the tests that create a machine with the scopes New machine starts from: MachineTests.
// Machines_CreateApiKey_ShowsCredentialsOnce and Machines_ResetApiKey_ShowsNewKey, and MachineCertificateTests.
// Certificates_CertificateMachine_DownloadsPfx and Certificates_SharedCertificateMachine_ResetsApiKeyOnly. The credential
// kind by its API name; the certificate tests also enable it in the project's machine policy.
public sealed record MachineModel(string CredentialKind);
