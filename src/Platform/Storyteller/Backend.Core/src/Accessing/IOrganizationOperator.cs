using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Accessing;

// What only the operator of the platform does with an organization: 2sInitDb registers it, the API never, so no request
// reaches it.
public interface IOrganizationOperator
{
    // Sets the type of an organization, either way. A personal organization belongs to one of its Owners: accountId, or
    // the only Owner without it, and the rule of one personal organization per account holds here too. The capacity of
    // the account is not checked. The type it already has changes nothing, except that the account of a personal
    // organization is made to name it when it doesn't.
    // NotFoundException when the organization doesn't exist, InvalidInputException for a wrong type or account,
    // ConflictException (PersonalOrganizationExists) when the account has another personal organization.
    Task<OrganizationTypeChange> SetTypeAsync(string organization, string type, string? accountId = null);
}
