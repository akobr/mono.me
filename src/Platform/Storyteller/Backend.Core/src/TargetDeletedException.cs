using System.Globalization;

namespace _42.Platform.Storyteller;

// The organization, project or view an operation addresses is deleted (it may still be restorable). The API answers it
// with 404, or 409 with asConflict (a create of a deleted name), and puts the notice into Details. Thrown only to a
// caller who passed the role or ownership check of the target, so nobody else learns of the deletion.
public sealed class TargetDeletedException : StorytellerException
{
    public TargetDeletedException(DeletionNotice notice, bool asConflict = false)
        : this(notice, asConflict, includesActor: true)
    {
    }

    private TargetDeletedException(DeletionNotice notice, bool asConflict, bool includesActor)
        : base(MessageOf(notice), ErrorCodeOf(notice))
    {
        Notice = notice;
        AsConflict = asConflict;
        IncludesActor = includesActor;
    }

    public DeletionNotice Notice { get; }

    public bool AsConflict { get; }

    // False for a machine: the answer leaves out who deleted the target.
    public bool IncludesActor { get; }

    public static string ErrorCodeOf(DeletionNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        return notice.Kind switch
        {
            DeletionTargetKind.Organization => ErrorCodes.OrganizationDeleted,
            DeletionTargetKind.Project => ErrorCodes.ProjectDeleted,
            DeletionTargetKind.View => ErrorCodes.ViewDeleted,
            _ => throw new ArgumentOutOfRangeException(nameof(notice), notice.Kind, "An unknown kind of deletion target."),
        };
    }

    // The same refusal without DeletedBy, for a machine.
    public TargetDeletedException WithoutActor()
    {
        return IncludesActor ? new TargetDeletedException(Notice, AsConflict, includesActor: false) : this;
    }

    private static string MessageOf(DeletionNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        var target = notice.Kind switch
        {
            DeletionTargetKind.Organization => $"The organization '{notice.Organization}'",
            DeletionTargetKind.Project => $"The project '{notice.Organization}.{notice.Project}'",
            _ => $"The view '{notice.View}' of the project '{notice.Organization}.{notice.Project}'",
        };

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{target} was deleted on {notice.DeletedAt:u}; it is restorable until {notice.PurgeAfter:u}.");
    }
}
