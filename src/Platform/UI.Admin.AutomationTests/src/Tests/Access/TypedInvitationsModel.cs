namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of InvitationTests.Invitations_TypedList_SendsOneRoleAndExpiry in InvitationTests.json: the addresses in lower
// case, as the invitations list them; the text the test types key by key, with the first address in upper case and
// different separators, the last one without a separator behind it; the role by its raw name, as "Role" lists it; and the
// days until the invitations expire.
public sealed record TypedInvitationsModel(string[] Emails, string Typed, string Role, int ExpiresInDays)
{
    public string Typed { get; } = ModelValue.Require(
        Typed,
        !Typed.Contains(Emails[0], StringComparison.Ordinal),
        "must have the first address in upper case");

    public string Role { get; } = ModelValue.Require(Role, Role != "Reader", "must not be Reader, which the dialog has picked already");

    public int ExpiresInDays { get; } = ModelValue.Require(
        ExpiresInDays,
        ExpiresInDays != 7,
        "must not be 7, which the dialog has filled in already");
}
