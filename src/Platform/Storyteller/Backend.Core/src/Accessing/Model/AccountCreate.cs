namespace _42.Platform.Storyteller.Accessing.Model;

public record class AccountCreate
{
    public required string IdentityId { get; init; }

    public required string UserName { get; init; }

    public required string Name { get; init; }

    // Both or neither. Without them the account starts with no memberships, for example from an invitation.
    public string? Organization { get; init; }

    public string? Project { get; init; }

    // The description of the new project; the account and the organization get none.
    public string? ProjectDescription { get; init; }

    // The type of the new organization (OrganizationTypes), as in AccessPointCreate: without it, the capacity of the
    // acceptance decides.
    public string? OrganizationType { get; init; }

    // The agreements accepted with the account, stored as its first acceptance. Null when nobody accepted them, for
    // example from an invitation or DbCreator: such an account is asked once at its sign-in.
    public AgreementAcceptanceCreate? Agreement { get; init; }
}
