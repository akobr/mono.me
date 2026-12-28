namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSecretsPolicyTests.SecretsPolicy_MoreMachines_AsksFirstAndIsKept in SettingsSecretsPolicyTests.json:
// the credential kind that the project must enable first, by its API name, and the box of these machines in "Only these
// machines get secrets", which the test ticks and unticks. Federated fits every target; a deployment may offer no
// certificates. The test expects the sentences about federated and API key machines.
public sealed record SecretMachinesModel(string CredentialKind, string Machines);
