using System;

namespace _42.Platform.Storyteller.Entities.Access;

// The deletion stamp of an access point: present while the organization or project is deleted, and on the stub its
// purge leaves (PurgedAt set) until the stub's ttl frees the name.
public record class AccessPointDeletionEntity
{
    public required string DeletionId { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    public DateTimeOffset? PurgedAt { get; init; }
}
