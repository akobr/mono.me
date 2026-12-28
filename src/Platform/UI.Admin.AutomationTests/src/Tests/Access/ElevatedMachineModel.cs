namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineTests.Machines_ManagementAndSecretsScopes_ShowOnDetail in MachineTests.json: the preset the machine
// starts from, the scope the test adds to it, its credential kind, and the id of a machine that does not exist.
public sealed record ElevatedMachineModel(string Preset, string AddedScope, string CredentialKind, string UnknownId);
