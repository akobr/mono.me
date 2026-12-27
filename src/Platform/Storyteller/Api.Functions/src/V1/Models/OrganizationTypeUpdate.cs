namespace _42.Platform.Storyteller.Api.V1.Models;

public record class OrganizationTypeUpdate
{
    // Commercial, or the type the organization has already (OrganizationTypes).
    public required string Type { get; init; }
}
