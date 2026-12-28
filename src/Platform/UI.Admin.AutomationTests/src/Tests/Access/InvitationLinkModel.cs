namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MyInvitationTests.MyInvitations_LandingSignedOut_ContinuesToSignIn in MyInvitationTests.json: the id and
// the token in the link of an invitation e-mail, both made up, so neither is a secret.
public sealed record InvitationLinkModel(string Id, string Token);
