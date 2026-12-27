namespace _42.Platform.Storyteller.Accessing.Model;

public record class AccessPointCreate
{
    public required string Organization { get; init; }

    public string? Project { get; init; }

    // The description of the new project; an organization created on the way gets none.
    public string? ProjectDescription { get; init; }

    // The type of a new organization (OrganizationTypes). Without it, a private person gets a personal organization and
    // everybody else a commercial one. For an existing organization it is left out, or the type it has.
    public string? OrganizationType { get; init; }

    // Not required: the API sets it from the caller, so clients do not send it.
    public string OwnerId { get; init; } = string.Empty;
}
