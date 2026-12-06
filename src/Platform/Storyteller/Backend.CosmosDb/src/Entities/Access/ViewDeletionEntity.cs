using System;

namespace _42.Platform.Storyteller.Entities.Access;

// The tombstone of a deleted view, on its project's access point (AccessPointEntity.DeletedViews), so one read of the
// point tells about the project and its views, and a view's delete fits one batch of the partition access.
public record class ViewDeletionEntity
{
    public required string DeletionId { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    // The view had a registration (view.{name}) when it was deleted; a restore registers it again only then.
    public bool WasRegistered { get; init; }
}
