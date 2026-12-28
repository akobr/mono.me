namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// A rule of a Federated machine as a test types it: the audience and the subject of the accepted tokens.
public sealed record FederationRuleEntry(string Audience, string Subject);
