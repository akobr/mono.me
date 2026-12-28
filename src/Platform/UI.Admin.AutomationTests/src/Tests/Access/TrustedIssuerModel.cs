namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of FederationTests.TrustedIssuers_AddEditDelete_UpdatesList in FederationTests.json: the trusted issuer the
// test adds from the GitHub Actions template, and the description its edit saves.
public sealed record TrustedIssuerModel(GitHubIssuerEntry Issuer, string Description);
