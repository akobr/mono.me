namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of FederationTests.TrustedIssuers_TemplatesAndValidation_GuideInput in FederationTests.json: the trusted issuer
// the project has already, whose name the dialog refuses a second time; a name that is not valid; and the new name with an
// http issuer, which the API refuses.
public sealed record TrustedIssuerInputModel(GitHubIssuerEntry Existing, string InvalidName, string NewName, string HttpIssuer);
