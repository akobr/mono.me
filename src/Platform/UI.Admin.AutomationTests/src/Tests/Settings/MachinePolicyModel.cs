namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsMachineAuthenticationTests.MachinePolicy_ChangeKindsAndLifetime_IsKept in
// SettingsMachineAuthenticationTests.json, the machine policy that the test saves. CredentialKinds: the enabled kinds by
// their API names, in the order the test checks them (the first one becomes the default). DefaultKind: the one of them that
// the test picks as the default of new machines, a certificate kind, because only these have a lifetime.
// CertificateLifetimeDays: 1 to 3650, not the deployment's default (365 on the mock).
public sealed record MachinePolicyModel(string[] CredentialKinds, string DefaultKind, int CertificateLifetimeDays);
