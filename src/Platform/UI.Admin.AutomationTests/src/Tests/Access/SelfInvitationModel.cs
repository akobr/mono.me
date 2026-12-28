namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MyInvitationTests.MyInvitations_SelfInvitation_DeclineThenAccept in MyInvitationTests.json: the id in the
// address of the invitation's landing, which a signed-in visitor passes whatever it is. The invited address is the user's
// own, which the test reads on the page, and the role is the one the Invite dialog starts with, because the test picks none.
public sealed record SelfInvitationModel(string LandingId);
