using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The deletion service of the lifecycle routes: it records each call (what, the target, who) and answers with a deletion
// of the target, or throws Failure, as the real service refuses a deleted ancestor or a race.
internal sealed class RecordingDeletions : IDeletionService
{
    public const string DeletionId = "0193a6f2c1d47a3b9e8f001122334455";

    public static readonly DateTimeOffset DeletedAt = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    public List<string> Calls { get; } = [];

    // Thrown by every call when set.
    public Exception? Failure { get; set; }

    // GetAccessPointDeletionAsync and GetViewDeletionAsync answer null (no deletion the caller may read).
    public bool HasNoDeletion { get; set; }

    public AccessCaller? LastCaller { get; private set; }

    public static AccessPointDeletion PointDeletion(string key, DeletionStatus status = DeletionStatus.Pending)
    {
        return new AccessPointDeletion
        {
            DeletionId = DeletionId,
            Key = key,
            Kind = key.Contains('.', StringComparison.Ordinal) ? DeletionTargetKind.Project : DeletionTargetKind.Organization,
            DeletedAt = DeletedAt,
            DeletedBy = AuditActor.Account(TestRequests.UserId, "Ada"),
            PurgeAfter = DeletedAt.AddDays(14),
            Status = status,
            CanRestore = status == DeletionStatus.Pending,
        };
    }

    public static ViewDeletion OfView(string organization, string project, string view)
    {
        return new ViewDeletion
        {
            DeletionId = DeletionId,
            Organization = organization,
            Project = project,
            View = view,
            WasRegistered = true,
            DeletedAt = DeletedAt,
            DeletedBy = AuditActor.Account(TestRequests.UserId, "Ada"),
            PurgeAfter = DeletedAt.AddDays(14),
            Status = DeletionStatus.Pending,
            CanRestore = true,
        };
    }

    // The notice of a deleted organization, as the service throws it for its projects (ancestor first).
    public static DeletionNotice OrganizationNotice(string organization)
    {
        return new DeletionNotice
        {
            Kind = DeletionTargetKind.Organization,
            Organization = organization,
            DeletionId = DeletionId,
            DeletedAt = DeletedAt,
            DeletedBy = AuditActor.Account("owner-1", "Owen"),
            PurgeAfter = DeletedAt.AddDays(14),
        };
    }

    public static DeletionNotice ProjectNotice(string organization, string project)
    {
        return OrganizationNotice(organization) with { Kind = DeletionTargetKind.Project, Project = project };
    }

    public Task<DeletionPreview> PreviewAccessPointAsync(string key, CancellationToken cancellationToken = default)
    {
        Record($"preview:{key}");
        return Task.FromResult(new DeletionPreview { Kind = KindOf(key), Key = key, Annotations = 3, CountedAt = DeletedAt });
    }

    public Task<AccessPointDeletion> DeleteAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"delete:{key}:{caller.Actor.Id}", caller);
        return Task.FromResult(PointDeletion(key));
    }

    public Task<AccessPointDeletion?> GetAccessPointDeletionAsync(string accessPointKey, string? deletionId, string actorId, CancellationToken cancellationToken = default)
    {
        Record($"deletion:{accessPointKey}:{deletionId ?? "latest"}:{actorId}");
        return Task.FromResult(HasNoDeletion ? null : PointDeletion(accessPointKey));
    }

    public Task<IReadOnlyList<AccessPointDeletion>> GetDeletionsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        Record($"deletions:{accountId}");
        return Task.FromResult<IReadOnlyList<AccessPointDeletion>>([PointDeletion("acme.web"), PointDeletion("acme")]);
    }

    public Task<AccessPoint> RestoreAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"restore:{key}:{caller.Actor.Id}", caller);
        return Task.FromResult(new AccessPoint { Key = key, AccessMap = new Dictionary<string, AccountRole> { [caller.Actor.Id] = AccountRole.Owner } });
    }

    public Task<AccessPointDeletion> RequestAccessPointPurgeAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"purge:{key}:{caller.Actor.Id}", caller);
        return Task.FromResult(PointDeletion(key) with { PurgeRequestedAt = DeletedAt.AddHours(1), PurgeRequestedBy = caller.Actor, CanRestore = false });
    }

    public Task<DeletionPreview> PreviewViewAsync(string organization, string project, string view, CancellationToken cancellationToken = default)
    {
        Record($"preview-view:{organization}.{project}.{view}");
        return Task.FromResult(new DeletionPreview { Kind = DeletionTargetKind.View, Key = $"{organization}.{project}.{view}", Annotations = 2, CountedAt = DeletedAt });
    }

    public Task<ViewDeletion> DeleteViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"delete-view:{organization}.{project}.{view}:{caller.Actor.Id}", caller);
        return Task.FromResult(OfView(organization, project, view));
    }

    public Task<ViewDeletion?> GetViewDeletionAsync(string organization, string project, string view, string? deletionId, CancellationToken cancellationToken = default)
    {
        Record($"deletion-view:{organization}.{project}.{view}:{deletionId ?? "latest"}");
        return Task.FromResult(HasNoDeletion ? null : OfView(organization, project, view));
    }

    public Task<View> RestoreViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"restore-view:{organization}.{project}.{view}:{caller.Actor.Id}", caller);
        return Task.FromResult(new View { Name = view, IsRegistered = true });
    }

    public Task<ViewDeletion> RequestViewPurgeAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"purge-view:{organization}.{project}.{view}:{caller.Actor.Id}", caller);
        return Task.FromResult(OfView(organization, project, view) with { PurgeRequestedAt = DeletedAt.AddHours(1), PurgeRequestedBy = caller.Actor, CanRestore = false });
    }

    private static DeletionTargetKind KindOf(string key)
    {
        return key.Contains('.', StringComparison.Ordinal) ? DeletionTargetKind.Project : DeletionTargetKind.Organization;
    }

    private void Record(string call, AccessCaller? caller = null)
    {
        Calls.Add(call);
        LastCaller = caller ?? LastCaller;

        if (Failure is not null)
        {
            throw Failure;
        }
    }
}
