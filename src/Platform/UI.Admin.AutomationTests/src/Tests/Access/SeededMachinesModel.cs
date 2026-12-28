namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MachineTests.Machines_Contributor_CannotResetElevatedMachines in MachineTests.json: the machines an Owner
// added, one with runtime scopes only, one with Configuration.Transfer, one with a secrets scope, and a Federated one with
// a management scope.
public sealed record SeededMachinesModel(
    SeededMachine Runtime,
    SeededMachine Transfer,
    SeededMachine Secrets,
    SeededFederatedMachine Federated);
