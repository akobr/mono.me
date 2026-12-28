namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// A trusted issuer that a test adds from the GitHub Actions template: its name and the accepted value of
// repository_owner_id. A part of the models of FederationTests.
public sealed record GitHubIssuerEntry(string Name, string RepositoryOwnerId);
