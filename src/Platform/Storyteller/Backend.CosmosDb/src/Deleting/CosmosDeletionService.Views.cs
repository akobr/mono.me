using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Entities.Annotations;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Deleting;

// The lifecycle of a view: its tombstone lives on its project's access point (DeletedViews), so the delete, the restore
// and their records are one batch of core "access" with the job, and one read of the point tells about the project and
// all its views. The view's data stays untouched until the purge.
public partial class CosmosDeletionService
{
    public async Task<ViewDeletion> DeleteViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = ViewTarget.Create(organization, project, view);
        ViewEntity? registration = null;
        var isFound = false;

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureProjectExists(target, points);
            DecideViewRole(caller, target, points, "delete");
            EnsureProjectActive(points);

            if (target.View == Constants.DefaultViewName)
            {
                throw new ConflictException($"The view '{target.View}' always exists; it is never deleted.", ErrorCodes.DefaultViewProtected);
            }

            if (point.Entity.DeletedViews?.GetValueOrDefault(target.View) is { } tombstone)
            {
                // A repeated delete: the deletion as it is, and nothing recorded.
                var (existing, _) = await ReadJobAsync(tombstone.DeletionId, cancellationToken);
                return ToViewDeletion(existing ?? JobOf(target, point.Entity, tombstone), mayManage: true, isAncestorDeleted: false);
            }

            // Asked only after the role, so nobody else learns whether the view exists.
            if (!isFound)
            {
                (isFound, registration) = await FindViewAsync(target, cancellationToken);

                if (!isFound)
                {
                    throw new NotFoundException($"The {target.Noun} doesn't exist.");
                }
            }

            var now = _timeProvider.GetUtcNow();
            var deletionId = Guid.CreateVersion7(now).ToString("N");
            var purgeAfter = now + _options.Retention;
            var wasRegistered = registration is not null;
            var deletedViews = point.Entity.DeletedViews is null
                ? new Dictionary<string, ViewDeletionEntity>(StringComparer.Ordinal)
                : new Dictionary<string, ViewDeletionEntity>(point.Entity.DeletedViews, StringComparer.Ordinal);
            deletedViews[target.View] = new ViewDeletionEntity
            {
                DeletionId = deletionId,
                DeletedAt = now,
                DeletedBy = caller.Actor,
                PurgeAfter = purgeAfter,
                WasRegistered = wasRegistered,
            };

            // The identity of a view's job is its project's, so a receipt never reaches a later project of the same name.
            var job = new DeletionEntity
            {
                DeletionId = deletionId,
                Kind = DeletionTargetKind.View,
                Organization = target.Organization,
                Project = target.Project,
                View = target.View,
                Key = target.ProjectKey,
                TargetCreatedAt = point.Entity.CreatedAt,
                TargetInstance = point.Entity.Instance,
                DeletedAt = now,
                DeletedBy = caller.Actor,
                PurgeAfter = purgeAfter,
                Status = DeletionStatus.Pending,
                Stage = DeletionStage.Machines,
                WasRegistered = wasRegistered,
                NextAttemptAt = DeletionTiming.EarliestAttemptAt(now, purgeAfter),
            };

            var batch = new AccessBatch(Core);
            batch.ReplacePoint(point.Entity with { DeletedViews = deletedViews }, point.ETag);
            batch.CreateJob(job);
            batch.CreateRecord(_audit.ForAccessPoint(target.ProjectKey, new AccessAuditChange(AccessAuditAction.ViewDeleted, caller)
            {
                Target = AccessAuditTarget.View(target.View),
                NewValue = AccessAuditValues.Json(new DeletionValue(deletionId, purgeAfter)),
                Detail = RestorableUntil(purgeAfter),
            }));

            if (await batch.ExecuteAsync($"Deleting the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                Evict(target.Organization, target.Project);
                _logger.LogInformation(
                    "The view {View} of {Project} was deleted ({DeletionId}); it is restorable until {PurgeAfter}.",
                    target.View,
                    target.ProjectKey,
                    deletionId,
                    purgeAfter);
                return ToViewDeletion(job, mayManage: true, isAncestorDeleted: false);
            }

            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    public async Task<View> RestoreViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = ViewTarget.Create(organization, project, view);

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureProjectExists(target, points);
            DecideViewRole(caller, target, points, "restore");
            EnsureProjectActive(points);

            if (point.Entity.DeletedViews?.GetValueOrDefault(target.View) is not { } tombstone)
            {
                // A restore of an active view: the view as it is, and nothing recorded.
                return await GetActiveViewAsync(target, cancellationToken);
            }

            var (job, jobETag) = await ReadJobAsync(tombstone.DeletionId, cancellationToken);
            EnsureRestorable(job, target.Noun);

            var now = _timeProvider.GetUtcNow();
            var remaining = new Dictionary<string, ViewDeletionEntity>(point.Entity.DeletedViews!, StringComparer.Ordinal);
            remaining.Remove(target.View);

            var batch = new AccessBatch(Core);
            batch.ReplacePoint(point.Entity with { DeletedViews = remaining.Count == 0 ? null : remaining }, point.ETag);
            AddRestoredJob(batch, job, jobETag, caller, now);
            batch.CreateRecord(_audit.ForAccessPoint(target.ProjectKey, new AccessAuditChange(AccessAuditAction.ViewRestored, caller)
            {
                Target = AccessAuditTarget.View(target.View),
                OldValue = AccessAuditValues.Json(new DeletionValue(tombstone.DeletionId, tombstone.PurgeAfter)),
            }));

            if (await batch.ExecuteAsync($"Restoring the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                Evict(target.Organization, target.Project);
                _logger.LogInformation("The view {View} of {Project} was restored ({DeletionId}).", target.View, target.ProjectKey, tombstone.DeletionId);

                // The registration, when the view had one, stayed in place during the window.
                var (_, registration) = await FindViewAsync(target, cancellationToken);
                return registration?.ToView() ?? ImplicitView(target.View);
            }

            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    public async Task<ViewDeletion> RequestViewPurgeAsync(string organization, string project, string view, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = ViewTarget.Create(organization, project, view);

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureProjectExists(target, points);
            DecideViewRole(caller, target, points, "purge");
            EnsureProjectActive(points);

            if (point.Entity.DeletedViews?.GetValueOrDefault(target.View) is not { } tombstone)
            {
                // An active view is not purged; a view that does not exist at all is not found.
                await GetActiveViewAsync(target, cancellationToken);
                throw new ConflictException($"The {target.Noun} is not deleted; delete it first.", ErrorCodes.TargetNotDeleted);
            }

            var (job, jobETag) = await ReadJobAsync(tombstone.DeletionId, cancellationToken);

            if (job is null)
            {
                throw new InvalidOperationException($"The deletion {tombstone.DeletionId} of the {target.Noun} has no job.");
            }

            if (job.Status != DeletionStatus.Pending || job.PurgeRequestedAt is not null)
            {
                return ToViewDeletion(job, mayManage: true, isAncestorDeleted: false);
            }

            var updated = RequestPurge(job, caller);

            // The project's point is not changed; it is in the batch only to guard the role decision.
            var batch = new AccessBatch(Core);
            batch.ReplacePoint(point.Entity, point.ETag);
            batch.ReplaceJob(updated, jobETag!);

            if (await batch.ExecuteAsync($"Requesting the purge of the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                _logger.LogInformation(
                    "The purge of the view {View} of {Project} ({DeletionId}) was requested; it starts at {NextAttemptAt} at the earliest.",
                    target.View,
                    target.ProjectKey,
                    job.DeletionId,
                    updated.NextAttemptAt);
                return ToViewDeletion(updated, mayManage: true, isAncestorDeleted: false);
            }

            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    private static StoredAccessPoint EnsureProjectExists(ViewTarget target, TargetPoints points)
    {
        if (points.Project is not { } project || project.Entity.IsStub())
        {
            throw new NotFoundException($"The project '{target.ProjectKey}' doesn't exist.");
        }

        return project;
    }

    // A view is managed by the Administrators (and Owners) of its project, by the project's access point.
    private static Authority DecideViewRole(AccessCaller caller, ViewTarget target, TargetPoints points, string action)
    {
        if (caller.Actor.Kind == AuditActorKind.System)
        {
            return Authority.System;
        }

        if (caller.Actor.Kind == AuditActorKind.Account && RoleOf(points.Project, caller.Actor.Id) >= AccountRole.Administrator)
        {
            return Authority.ProjectAdministrator;
        }

        throw new AccessDeniedException($"The account '{caller.Actor.Id}' can't {action} the {target.Noun}: it needs the Administrator role of the project.");
    }

    // Ancestor first: the organization's stamp, then the project's.
    private static void EnsureProjectActive(TargetPoints points)
    {
        if (points.Organization?.Entity.ToDeletionNotice() is { } organization)
        {
            throw new TargetDeletedException(organization);
        }

        if (points.Project?.Entity.ToDeletionNotice() is { } project)
        {
            throw new TargetDeletedException(project);
        }
    }

    private static View ImplicitView(string name)
    {
        return new View { Name = name, IsDefault = name == Constants.DefaultViewName };
    }

    private static DeletionEntity JobOf(ViewTarget target, AccessPointEntity point, ViewDeletionEntity tombstone)
    {
        return new DeletionEntity
        {
            DeletionId = tombstone.DeletionId,
            Kind = DeletionTargetKind.View,
            Organization = target.Organization,
            Project = target.Project,
            View = target.View,
            Key = target.ProjectKey,
            TargetCreatedAt = point.CreatedAt,
            TargetInstance = point.Instance,
            DeletedAt = tombstone.DeletedAt,
            DeletedBy = tombstone.DeletedBy,
            PurgeAfter = tombstone.PurgeAfter,
            Status = DeletionStatus.Pending,
            WasRegistered = tombstone.WasRegistered,
            NextAttemptAt = DeletionTiming.EarliestAttemptAt(tombstone.DeletedAt, tombstone.PurgeAfter),
        };
    }

    private ViewDeletion ToViewDeletion(DeletionEntity job, bool mayManage, bool isAncestorDeleted)
    {
        return job.ToViewDeletion(
            canRestore: mayManage && !isAncestorDeleted && IsRestorable(job),
            withDetails: mayManage);
    }

    // An active view as the view service lists it: registered, or found in the data; default always exists.
    private async Task<View> GetActiveViewAsync(ViewTarget target, CancellationToken cancellationToken)
    {
        var (isFound, registration) = await FindViewAsync(target, cancellationToken);

        if (registration is not null)
        {
            return registration.ToView();
        }

        if (!isFound)
        {
            throw new NotFoundException($"The {target.Noun} doesn't exist.");
        }

        return ImplicitView(target.View);
    }

    // Whether the view exists: default always, a registered one by its registration in {project}.meta, an implicit one
    // by any item of the project with its ViewName (one item is enough), never by an item of a legacy sibling project
    // ("web.v2" of "web"), which the view's purge would not remove; the siblings are listed when not given.
    private Task<(bool IsFound, ViewEntity? Registration)> FindViewAsync(ViewTarget target, CancellationToken cancellationToken)
    {
        return FindViewAsync(target, siblings: null, cancellationToken);
    }

    private async Task<(bool IsFound, ViewEntity? Registration)> FindViewAsync(
        ViewTarget target,
        IReadOnlyList<string>? siblings,
        CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(target.Organization);
        var registration = await repository.Container.TryReadItemAsync(
            $"{ViewEntity.IdPrefix}{target.View}",
            repository.Key(ViewEntity.GetPartitionKey(target.Project)),
            stream => stream.DeserializeSystemTextJson<ViewEntity>(_serializerOptions),
            cancellationToken: cancellationToken);

        if (registration is not null)
        {
            return (true, registration);
        }

        if (target.View == Constants.DefaultViewName)
        {
            return (true, null);
        }

        siblings ??= await ListDottedSiblingsAsync(target.Organization, target.Project, cancellationToken);
        var query = repository.WithOrganization(DottedSiblings.Apply(
            new QueryDefinition(
                $"SELECT TOP 1 VALUE c.id FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} "
                + $"AND STARTSWITH(c.PartitionKey, @prefix) AND c.ViewName = @view{DottedSiblings.Conditions(siblings.Count)}"),
            target.Project,
            siblings)
            .WithParameter("@prefix", $"{target.Project}.")
            .WithParameter("@view", target.View));

        try
        {
            using var iterator = repository.Container.GetItemQueryIterator<string>(query, requestOptions: repository.QueryOptions());

            while (iterator.HasMoreResults)
            {
                if ((await iterator.ReadNextAsync(cancellationToken)).Count > 0)
                {
                    return (true, null);
                }
            }
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // No container organizations yet: no data.
        }

        return (false, null);
    }

    private sealed record ViewTarget(string Organization, string Project, string View)
    {
        public string ProjectKey => $"{Organization}.{Project}";

        public string Noun => $"view '{View}' of the project '{ProjectKey}'";

        // The names as given, trimmed. The API refuses a dotted organization or project of a route (400 InvalidName,
        // 424-241); for any other caller "acme.app" with "x" names the access point "acme.app.x", split at its first dot as
        // AccessPointTarget splits a key, so the job, the tombstone and the purge all address one project. A view keeps its
        // name, so a legacy one that breaks the name rules (Prod) can still be deleted; one with a dot has no route.
        public static ViewTarget Create(string organization, string project, string view)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(organization);
            ArgumentException.ThrowIfNullOrWhiteSpace(project);
            ArgumentException.ThrowIfNullOrWhiteSpace(view);
            var segments = $"{organization.Trim()}.{project.Trim()}".Split('.', 2);

            if (segments.Any(string.IsNullOrWhiteSpace))
            {
                throw new NotFoundException($"The project '{organization}.{project}' doesn't exist.");
            }

            return new ViewTarget(segments[0], segments[1], view.Trim());
        }
    }
}
