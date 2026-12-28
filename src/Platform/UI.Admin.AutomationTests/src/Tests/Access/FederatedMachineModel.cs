namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of FederationTests.Federation_NoIssuerToFederatedMachine_ShowsSetup in FederationTests.json: the credential
// kind the test enables in the machine policy and picks in New machine, the trusted issuer it adds, and the subject of the
// machine's rule.
public sealed record FederatedMachineModel(string CredentialKind, GitHubIssuerEntry Issuer, string Subject);
