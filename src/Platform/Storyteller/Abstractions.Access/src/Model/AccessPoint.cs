using System.Collections.Generic;

namespace _42.Platform.Storyteller;

public record class AccessPoint : IAccessPoint
{
    public required string Key { get; init; }

    public required IReadOnlyDictionary<string, AccountRole> AccessMap { get; init; }

    // Personal or Commercial (OrganizationTypes); only an organization has a type, always null for a project.
    public string? Type { get; init; }

    public MachineAuthenticationPolicy? MachineAuthentication { get; init; }

    // Only a project has a description; always null for an organization.
    public string? Description { get; init; }

    // Only a project has settings; always null for an organization.
    public ProjectSettings? Settings { get; init; }

    // The stamp of a deleted organization or project (its own, not an organization's over its project); null on an
    // active one.
    public DeletionNotice? Deletion { get; init; }
}
