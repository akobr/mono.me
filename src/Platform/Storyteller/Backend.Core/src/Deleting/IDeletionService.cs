using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Deleting;

// The lifecycle of deleting an organization, a project or a view: a delete stamps the target and opens its restore
// window, a restore undoes it while the job is Pending, and the worker (IDeletionWorker) purges it afterwards. The API
// checks roles, actors, the confirmation and the step-up before it calls this service; the service decides the role
// again on the access points it writes. Ancestor first: a project of a deleted organization answers
// OrganizationDeleted, a view of a deleted project ProjectDeleted; a target that does not exist answers NotFound.
public interface IDeletionService
{
    // What deleting the organization or project would remove; counts cached for a few minutes per instance.
    Task<DeletionPreview> PreviewAccessPointAsync(string key, CancellationToken cancellationToken = default);

    // Deletes an organization (with all its projects) or a project; a repeated delete returns the existing deletion.
    Task<AccessPointDeletion> DeleteAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default);

    // The latest deletion of the key, or the one with deletionId; null when there is none the actor may read.
    Task<AccessPointDeletion?> GetAccessPointDeletionAsync(string accessPointKey, string? deletionId, string actorId, CancellationToken cancellationToken = default);

    // The open deletions (Pending, Purging, Failed) the account may restore or purge, newest first.
    Task<IReadOnlyList<AccessPointDeletion>> GetDeletionsAsync(string accountId, CancellationToken cancellationToken = default);

    // Undoes a Pending deletion; DeletionInProgress once the purge has claimed it.
    Task<AccessPoint> RestoreAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default);

    // "Delete now": the purge starts at the next run once the settling time has passed; TargetNotDeleted on an active
    // target.
    Task<AccessPointDeletion> RequestAccessPointPurgeAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default);

    Task<DeletionPreview> PreviewViewAsync(string organization, string project, string view, CancellationToken cancellationToken = default);

    // Deletes a view; the view default answers DefaultViewProtected.
    Task<ViewDeletion> DeleteViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default);

    Task<ViewDeletion?> GetViewDeletionAsync(string organization, string project, string view, string? deletionId, CancellationToken cancellationToken = default);

    Task<View> RestoreViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default);

    Task<ViewDeletion> RequestViewPurgeAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default);
}
