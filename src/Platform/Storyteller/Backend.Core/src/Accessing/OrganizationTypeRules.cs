namespace _42.Platform.Storyteller.Accessing;

// Who gets which type of an organization, apart from what is stored: the access service and the operator's command
// (2sInitDb organization type) decide by the same rules.
public static class OrganizationTypeRules
{
    // The type as written in OrganizationTypes, or null for anything else.
    public static string? Known(string? type)
    {
        return type switch
        {
            OrganizationTypes.Personal => OrganizationTypes.Personal,
            OrganizationTypes.Commercial => OrganizationTypes.Commercial,
            _ => null,
        };
    }

    // The type a request names, or InvalidInputException.
    public static string Parse(string? type)
    {
        return Known(type) ?? throw new InvalidInputException(
            $"'{type}' is no type of an organization: use {OrganizationTypes.Personal} or {OrganizationTypes.Commercial}.",
            ErrorCodes.InvalidOrganizationType);
    }

    // The type of a stored organization: one without a type is commercial.
    public static string Of(string? stored)
    {
        return Known(stored) ?? OrganizationTypes.Commercial;
    }

    // The type of a new organization: the requested one, else a personal one for a private person and a commercial one
    // for everybody else. signedUpAs is the capacity of the owner's account (AgreementSignUps); an account that accepted
    // no agreement acts for a business.
    public static string ForNew(string? requested, string? signedUpAs)
    {
        if (requested is null)
        {
            return signedUpAs == AgreementSignUps.Consumer ? OrganizationTypes.Personal : OrganizationTypes.Commercial;
        }

        var type = Parse(requested);

        if (type == OrganizationTypes.Commercial)
        {
            EnsureBusinessAccount(signedUpAs);
        }

        return type;
    }

    public static void EnsureBusinessAccount(string? signedUpAs)
    {
        if (signedUpAs == AgreementSignUps.Consumer)
        {
            throw new ConflictException(
                "A commercial organization needs a business account, and this account signed up as a private person: accept the agreements as a business first.",
                ErrorCodes.BusinessAccountRequired);
        }
    }

    // A project added to an organization changes nothing about it: a type sent along has to be the one it has.
    public static void EnsureSame(string organization, string? stored, string? requested)
    {
        if (requested is not null && Parse(requested) != Of(stored))
        {
            throw new InvalidInputException(
                $"The organization '{organization}' exists and is {Of(stored)}: its type is not changed by adding a project to it.",
                ErrorCodes.InvalidOrganizationType);
        }
    }

    public static ConflictException PersonalOrganizationExists(string accountId, string organization)
    {
        return new ConflictException(
            $"The account '{accountId}' has a personal organization already, '{organization}'. An account has one: switch it to a commercial one first.",
            ErrorCodes.PersonalOrganizationExists);
    }

    public static InvalidInputException PersonalOrganizationNeedsAccount(string accountId)
    {
        return new InvalidInputException(
            $"A personal organization belongs to an account, and the account '{accountId}' doesn't exist.",
            ErrorCodes.InvalidOrganizationType);
    }
}
