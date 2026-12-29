namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of FederationTests.Federation_EditRules_SavesAndValidates in FederationTests.json: the trusted issuer and the
// subject of the machine's rule, the subject that replaces it, and the second rule, which the API refuses for its audience.
public sealed record FederationRulesModel(
    GitHubIssuerEntry Issuer,
    string Subject,
    string ChangedSubject,
    FederationRuleEntry RefusedRule)
{
    public string ChangedSubject { get; } = ModelValue.Require(ChangedSubject, ChangedSubject != Subject, "must differ from subject");
}
