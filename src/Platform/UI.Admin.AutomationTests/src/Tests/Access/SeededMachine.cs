namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// A machine that a test adds to the mock as its Owner would (MockApi.AddMachineAsync): its id, its scopes and its credential
// kind by the names of the API ("ConfigurationTransfer", not "Configuration.Transfer"). A part of SeededMachinesModel.
public sealed record SeededMachine(string Id, string[] Scopes, string CredentialKind);
