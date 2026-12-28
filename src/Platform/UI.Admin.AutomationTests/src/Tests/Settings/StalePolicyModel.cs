namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSecretsPolicyTests.SecretsPolicy_SaveStalePolicy_IsRefused in SettingsSecretsPolicyTests.json: the
// credential kind and the box of the machines that the test limits the secrets to (as in SecretMachinesModel), and the
// recipient that another writer adds meanwhile.
public sealed record StalePolicyModel(string CredentialKind, string Machines, RecipientEntry OtherRecipient);
