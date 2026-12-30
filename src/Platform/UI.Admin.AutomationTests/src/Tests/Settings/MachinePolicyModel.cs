namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsMachineAuthenticationTests.MachinePolicy_ChangeKindsAndLifetime_IsKept in
// SettingsMachineAuthenticationTests.json, the machine policy that the test saves. CredentialKinds: the enabled kinds by
// their API names, in the order the test checks them (the first one becomes the default). DefaultKind: the one of them that
// the test picks as the default of new machines, a certificate kind, because only these have a lifetime.
// CertificateLifetimeDays: 1 to 3650, not the deployment's default (365 on the mock).
public sealed record MachinePolicyModel(string[] CredentialKinds, string DefaultKind, int CertificateLifetimeDays)
{
    public string DefaultKind { get; } = ModelValue.Require(
        DefaultKind,
        DefaultKind is "Certificate" or "CertificateAndApiKey" && CredentialKinds.Contains(DefaultKind) && DefaultKind != CredentialKinds[0],
        "must be Certificate or CertificateAndApiKey, which have a lifetime, and one of credentialKinds, but not the first, which is the default without a pick");

    public int CertificateLifetimeDays { get; } = ModelValue.Require(
        CertificateLifetimeDays,
        CertificateLifetimeDays is >= 1 and <= 3650 and not 365,
        "must be 1 to 3650, but not 365, the default");
}
