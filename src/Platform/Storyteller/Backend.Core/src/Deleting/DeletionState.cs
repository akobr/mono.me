namespace _42.Platform.Storyteller.Deleting;

// The stamps of an organization, a project and the project's views, and the identity of their access points. A target
// is deleted when its organization, its project or (for a view) its own tombstone carries a stamp; the ancestor's stamp
// wins ("ancestor first"), since an organization's deletion stamps only the organization.
public sealed record class DeletionState(
    DeletionNotice? Organization,
    DeletionNotice? Project,
    IReadOnlyDictionary<string, DeletionNotice> Views)
{
    private static readonly IReadOnlyDictionary<string, DeletionNotice> NoViews = new Dictionary<string, DeletionNotice>(StringComparer.Ordinal);

    // Nothing is deleted; the points exist, of unknown identity.
    public static DeletionState None { get; } = new(null, null, NoViews);

    // False when the organization's access point does not exist.
    public bool OrganizationExists { get; init; } = true;

    // False when a project was read and its access point does not exist; true when no project was read.
    public bool ProjectExists { get; init; } = true;

    // When the organization's point was created; null for a point created before it was recorded.
    public DateTimeOffset? OrganizationCreatedAt { get; init; }

    // When the project's point was created; null for a point created before it was recorded, or no project.
    public DateTimeOffset? ProjectCreatedAt { get; init; }

    // The instance of the project (12 hex characters): a project of the same name created again gets another one. Null
    // for a project created before instances, or no project.
    public string? ProjectInstance { get; init; }

    public bool IsDeleted(string? view = null) => Find(view) is not null;

    // The stamp that makes the target deleted: the organization's, else the project's, else the view's.
    public DeletionNotice? Find(string? view = null)
    {
        if (Organization is not null)
        {
            return Organization;
        }

        if (Project is not null)
        {
            return Project;
        }

        return view is not null && Views.TryGetValue(view, out var notice) ? notice : null;
    }

    // Whether a write buffered in memory since recordedAt (usage counts, aggregated binding reads) may still be stored:
    // its target (the view included) is not deleted, its project's point exists, and neither point was created after the
    // write was first recorded (then the write belonged to an earlier target of the same name). So a flush that keeps
    // failing never writes into a purged or re-created target.
    public bool AcceptsBufferedWrite(string? view, DateTimeOffset recordedAt)
    {
        return !IsDeleted(view)
            && ProjectExists
            && (OrganizationCreatedAt is null || OrganizationCreatedAt <= recordedAt)
            && (ProjectCreatedAt is null || ProjectCreatedAt <= recordedAt);
    }

    // Whether the project of this state is still the one of an earlier state: its point exists, and no other project of the
    // same name was created since (after a purge that ended in between). True when the earlier state had no point.
    public bool IsSameProjectAs(DeletionState earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);

        return !earlier.ProjectExists
            || (ProjectExists && ProjectInstance == earlier.ProjectInstance && ProjectCreatedAt == earlier.ProjectCreatedAt);
    }

    // Throws TargetDeletedException (404, or 409 with asConflict) when the target is deleted.
    public void EnsureActive(string? view = null, bool asConflict = false)
    {
        if (Find(view) is { } notice)
        {
            throw new TargetDeletedException(notice, asConflict);
        }
    }
}
