namespace _42.Platform.Storyteller.Api.Models;

// The Details of a 404 (or 409) OrganizationDeleted, ProjectDeleted or ViewDeleted: the deletion notice of the target.
// A machine gets it without DeletedBy (null, left out of the JSON).
public sealed record class DeletedTargetDetails
{
    public required DeletionTargetKind Kind { get; init; }

    public required string Organization { get; init; }

    public string? Project { get; init; }

    public string? View { get; init; }

    public required string DeletionId { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public AuditActor? DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    public static DeletedTargetDetails Of(TargetDeletedException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var notice = exception.Notice;

        return new DeletedTargetDetails
        {
            Kind = notice.Kind,
            Organization = notice.Organization,
            Project = notice.Project,
            View = notice.View,
            DeletionId = notice.DeletionId,
            DeletedAt = notice.DeletedAt,
            DeletedBy = exception.IncludesActor ? notice.DeletedBy : null,
            PurgeAfter = notice.PurgeAfter,
        };
    }
}
