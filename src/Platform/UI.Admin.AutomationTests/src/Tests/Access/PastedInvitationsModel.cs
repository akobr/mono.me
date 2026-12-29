using System.Text.RegularExpressions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of InvitationTests.Invitations_PastedListToOrganization_SendsEach in InvitationTests.json: the addresses that
// get an invitation, and the text the test pastes, a mail client's list with display names, a quoted name with a comma and
// the first address a second time.
public sealed record PastedInvitationsModel(string[] Emails, string Pasted)
{
    public string Pasted { get; } = ModelValue.Require(
        Pasted,
        Pasted.Split(Emails[0]).Length == 3 && Regex.IsMatch(Pasted, "\"[^\"]*,[^\"]*\"\\s*<"),
        "must have the first address twice and a quoted name with a comma before an address");
}
