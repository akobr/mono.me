namespace _42.Platform.Storyteller.Accessing.Model;

// The result of IOrganizationOperator.SetTypeAsync. AccountId is the account a personal organization belongs to.
public sealed record OrganizationTypeChange(string Organization, string PreviousType, string Type, string? AccountId)
{
    public bool IsChanged => PreviousType != Type;
}
