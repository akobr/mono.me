namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// A Federated machine that a test adds to the mock, with the trusted issuer and the subject of its one rule; the rule's
// audience is the project's token endpoint, which the test computes. A part of SeededMachinesModel.
public sealed record SeededFederatedMachine(string Id, string[] Scopes, string CredentialKind, string Issuer, string Subject);
