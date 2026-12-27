namespace _42.Platform.Storyteller.Api.V1.Models;

public record class AccountCreate
{
    // Both or neither. Without them the account starts with no memberships; join through an invitation.
    public string? Organization { get; init; }

    public string? Project { get; init; }

    // The description of the new project; only with an organization and a project.
    public string? ProjectDescription { get; init; }

    // The type of the new organization, Personal or Commercial (OrganizationTypes); only with an organization and a
    // project. Without it, a private person gets a personal organization and everybody else a commercial one.
    public string? OrganizationType { get; init; }

    // The versions of the agreements the client showed (GET v1/access/agreements). A deployment that asks for the
    // agreements creates the account only with the current ones, and records them as its acceptance; one that asks for
    // none ignores them. A private person needs only the CLA; a DPA version they send is not recorded.
    public string? CustomerLicenseVersion { get; init; }

    public string? DataProcessingVersion { get; init; }

    // Business or Consumer (AgreementSignUps), as written, and that the person is at least 18 (true). A deployment that
    // asks for the agreements needs both (400 SignUpIncomplete); one that asks for none ignores them.
    public string? SignedUpAs { get; init; }

    public bool? AgeConfirmed { get; init; }
}
