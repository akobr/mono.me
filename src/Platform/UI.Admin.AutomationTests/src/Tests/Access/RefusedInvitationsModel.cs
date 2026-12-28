namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of InvitationTests.Invitations_InvalidAndPendingAddresses_AreRefused in InvitationTests.json: a text that is no
// address; the address the test invites twice, whose pending invitation refuses the second; and the one it sends with it.
public sealed record RefusedInvitationsModel(string Invalid, string Pending, string Other);
