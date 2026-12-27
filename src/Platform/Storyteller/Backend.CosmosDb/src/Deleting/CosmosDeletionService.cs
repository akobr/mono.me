using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Deleting;

// The lifecycle of deleting an organization, a project or a view (docs/Platform/Storyteller/access.md#deletion). Every
// change is one transactional batch of core "access": the access point with its stamp (or a view's tombstone on its
// project's point), the job "del.{DeletionId}" and the access audit record, so none exists without the others. The role
// is decided in every attempt on the access points read for it, and the point that grants it is in the batch with its
// ETag, so a demotion between the read and the write fails the batch and the next attempt decides again. The role comes
// before the deletion: only a caller who may manage the target learns that it or its ancestor is deleted.
public partial class CosmosDeletionService : IDeletionService
{
    // A concurrent change of an access point (a membership, a policy, another view's delete) moves its ETag: the point
    // and the job are read again and the change is tried once more, up to this many times.
    private const int MaxAttempts = 3;

    private const string Partition = AccessPointEntity.Partition;

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly DeletionOptions _options;
    private readonly IMemoryCache _cache;
    private readonly IDeletionProtection _protection;
    private readonly TimeProvider _timeProvider;
    private readonly AccessAuditRecords _audit;
    private readonly ILogger<CosmosDeletionService> _logger;

    public CosmosDeletionService(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        IOptions<DeletionOptions> options,
        IMemoryCache cache,
        IDeletionProtection? protection = null,
        TimeProvider? timeProvider = null,
        AccessAuditRecords? audit = null,
        ILogger<CosmosDeletionService>? logger = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _options = options.Value;
        _cache = cache;
        _protection = protection ?? NoDeletionProtection.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _audit = audit ?? AccessAuditRecords.Default;
        _logger = logger ?? NullLogger<CosmosDeletionService>.Instance;
    }

    // Who decided that the caller may manage the target: a trusted internal caller, or the point whose map grants it.
    private enum Authority
    {
        System,
        OrganizationOwner,
        ProjectOwner,
        ProjectAdministrator,
    }

    private enum BatchOutcome
    {
        Done,

        // An access point changed (412) or went (404) after the read: read again and decide again.
        PointChanged,

        // The job changed after the read: a claim of the purge, a purge request or another restore got there first.
        JobChanged,
    }

    private Container Core => _repositoryProvider.GetCore().Container;

    public async Task<AccessPointDeletion> DeleteAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = AccessPointTarget.Parse(key);

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureTargetExists(target, points);
            var authority = DecideAccessPointRole(caller, target, points, "delete");
            EnsureAncestorActive(target, points);

            if (point.Entity.Deletion is { } stamp)
            {
                // A repeated delete: the deletion as it is, and nothing recorded.
                var (existing, _) = await ReadJobAsync(stamp.DeletionId, cancellationToken);
                return ToAccessPointDeletion(existing ?? JobOf(target, point.Entity, stamp), mayManage: true, isAncestorDeleted: false);
            }

            EnsureNotProtected(target.Key);

            var now = _timeProvider.GetUtcNow();
            var deletionId = Guid.CreateVersion7(now).ToString("N");
            var purgeAfter = now + _options.Retention;

            // An organization's deletion lists every project it removes, members or not (a stub of a purged project is
            // gone already). Its projects are not stamped: they inherit the organization's stamp ("ancestor first").
            var projects = target.IsProject
                ? null
                : (await ListProjectPointsAsync(target.Organization, cancellationToken)).Select(project => project.Key).ToList();

            var job = new DeletionEntity
            {
                DeletionId = deletionId,
                Kind = target.Kind,
                Organization = target.Organization,
                Project = target.Project,
                Key = target.Key,
                TargetCreatedAt = point.Entity.CreatedAt,
                TargetInstance = point.Entity.Instance,
                DeletedAt = now,
                DeletedBy = caller.Actor,
                PurgeAfter = purgeAfter,
                Status = DeletionStatus.Pending,
                Stage = DeletionStage.Machines,
                Projects = projects,
                NextAttemptAt = DeletionTiming.EarliestAttemptAt(now, purgeAfter),
            };

            var batch = new AccessBatch(Core);
            batch.ReplacePoint(
                point.Entity with
                {
                    Deletion = new AccessPointDeletionEntity
                    {
                        DeletionId = deletionId,
                        DeletedAt = now,
                        DeletedBy = caller.Actor,
                        PurgeAfter = purgeAfter,
                    },
                },
                point.ETag);
            GuardAuthority(batch, authority, target, points);
            batch.CreateJob(job);
            batch.CreateRecord(_audit.ForAccessPoint(target.Key, new AccessAuditChange(AccessAuditAction.AccessPointDeleted, caller)
            {
                NewValue = AccessAuditValues.Json(new DeletionValue(deletionId, purgeAfter, projects)),
                Detail = RestorableUntil(purgeAfter),
            }));

            if (await batch.ExecuteAsync($"Deleting the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                Evict(target.Organization, target.Project, projects);
                _logger.LogInformation(
                    "The {Kind} {Key} was deleted ({DeletionId}); it is restorable until {PurgeAfter}.",
                    target.Kind,
                    target.Key,
                    deletionId,
                    purgeAfter);
                return ToAccessPointDeletion(job, mayManage: true, isAncestorDeleted: false);
            }

            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    public async Task<AccessPoint> RestoreAccessPointAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = AccessPointTarget.Parse(key);

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureTargetExists(target, points);
            var authority = DecideAccessPointRole(caller, target, points, "restore");
            EnsureAncestorActive(target, points);

            if (point.Entity.Deletion is not { } stamp)
            {
                // A restore of an active target: the target as it is, and nothing recorded.
                return ToRestoredPoint(point.Entity, caller, target, points);
            }

            var (job, jobETag) = await ReadJobAsync(stamp.DeletionId, cancellationToken);
            EnsureRestorable(job, target.Noun);

            var now = _timeProvider.GetUtcNow();
            var restored = point.Entity with { Deletion = null };
            var batch = new AccessBatch(Core);
            batch.ReplacePoint(restored, point.ETag);
            GuardAuthority(batch, authority, target, points);
            AddRestoredJob(batch, job, jobETag, caller, now);
            batch.CreateRecord(_audit.ForAccessPoint(target.Key, new AccessAuditChange(AccessAuditAction.AccessPointRestored, caller)
            {
                OldValue = AccessAuditValues.Json(new DeletionValue(stamp.DeletionId, stamp.PurgeAfter)),
            }));

            if (await batch.ExecuteAsync($"Restoring the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                Evict(target.Organization, target.Project, job?.Projects);
                _logger.LogInformation("The {Kind} {Key} was restored ({DeletionId}).", target.Kind, target.Key, stamp.DeletionId);
                return ToRestoredPoint(restored, caller, target, points);
            }

            // A claim of the purge that won the race shows on the next read as Purging: DeletionInProgress.
            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    public async Task<AccessPointDeletion> RequestAccessPointPurgeAsync(string key, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var target = AccessPointTarget.Parse(key);

        for (var attempt = 1; ; attempt++)
        {
            var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
            var point = EnsureTargetExists(target, points);
            var authority = DecideAccessPointRole(caller, target, points, "purge");
            EnsureAncestorActive(target, points);

            if (point.Entity.Deletion is not { } stamp)
            {
                throw new ConflictException($"The {target.Noun} is not deleted; delete it first.", ErrorCodes.TargetNotDeleted);
            }

            EnsureNotProtected(target.Key);

            var (job, jobETag) = await ReadJobAsync(stamp.DeletionId, cancellationToken);

            if (job is null)
            {
                throw new InvalidOperationException($"The deletion {stamp.DeletionId} of the {target.Noun} has no job.");
            }

            // Asked before, or the purge has started: the deletion as it is.
            if (job.Status != DeletionStatus.Pending || job.PurgeRequestedAt is not null)
            {
                return ToAccessPointDeletion(job, mayManage: true, isAncestorDeleted: false);
            }

            var updated = RequestPurge(job, caller);

            // The point is not changed (its PurgeAfter stays); it is in the batch only to guard the role decision.
            var batch = new AccessBatch(Core);
            batch.ReplacePoint(point.Entity, point.ETag);
            GuardAuthority(batch, authority, target, points);
            batch.ReplaceJob(updated, jobETag!);

            if (await batch.ExecuteAsync($"Requesting the purge of the {target.Noun}", cancellationToken) == BatchOutcome.Done)
            {
                _logger.LogInformation(
                    "The purge of the {Kind} {Key} ({DeletionId}) was requested; it starts at {NextAttemptAt} at the earliest.",
                    target.Kind,
                    target.Key,
                    job.DeletionId,
                    updated.NextAttemptAt);
                return ToAccessPointDeletion(updated, mayManage: true, isAncestorDeleted: false);
            }

            EnsureAttemptsLeft(attempt, target.Noun);
        }
    }

    // The access point that grants the caller's role joins the batch when it is not the one replaced anyway: an
    // ETag-guarded no-op replace, as CosmosAccessService.CreateAccessPointsAsync guards the organization.
    private static void GuardAuthority(AccessBatch batch, Authority authority, AccessPointTarget target, TargetPoints points)
    {
        if (authority == Authority.OrganizationOwner && target.IsProject && points.Organization is { } organization)
        {
            batch.ReplacePoint(organization.Entity, organization.ETag);
        }
    }

    // The point a lifecycle call addresses. A missing point and a stub (purged, its name not free yet) are not found.
    private static StoredAccessPoint EnsureTargetExists(AccessPointTarget target, TargetPoints points)
    {
        var point = target.IsProject ? points.Project : points.Organization;

        if (point is null || point.Entity.IsStub())
        {
            throw new NotFoundException($"The {target.Noun} doesn't exist.");
        }

        return point;
    }

    // An organization is managed by its Owners; a project by its Owners and the Owners of its organization (decision 2
    // of the issue). The access points' maps are the authority, as for every change of access.
    private static Authority DecideAccessPointRole(AccessCaller caller, AccessPointTarget target, TargetPoints points, string action)
    {
        if (caller.Actor.Kind == AuditActorKind.System)
        {
            return Authority.System;
        }

        if (caller.Actor.Kind == AuditActorKind.Account)
        {
            var accountId = caller.Actor.Id;

            if (target.IsProject && RoleOf(points.Project, accountId) == AccountRole.Owner)
            {
                return Authority.ProjectOwner;
            }

            if (RoleOf(points.Organization, accountId) == AccountRole.Owner)
            {
                return Authority.OrganizationOwner;
            }
        }

        var needed = target.IsProject ? "the Owner role of the project or of its organization" : "the Owner role of the organization";
        throw new AccessDeniedException($"The account '{caller.Actor.Id}' can't {action} the {target.Noun}: it needs {needed}.");
    }

    // An Owner of the organization may restore a project without a role in it, but reading the point (its members, the
    // machine authentication policy, the description and the settings) needs Administrator of the project, as
    // GET v1/access/points/{key} does: such a caller gets only the key and the deletion.
    private static AccessPoint ToRestoredPoint(AccessPointEntity entity, AccessCaller caller, AccessPointTarget target, TargetPoints points)
    {
        var point = entity.ToAccessPoint();
        return target.IsProject
            && caller.Actor.Kind == AuditActorKind.Account
            && RoleOf(points.Project, caller.Actor.Id) < AccountRole.Administrator
            ? point with { AccessMap = new Dictionary<string, AccountRole>(), MachineAuthentication = null, Description = null, Settings = null }
            : point;
    }

    // Ancestor first: a project of a deleted organization is deleted with it.
    private static void EnsureAncestorActive(AccessPointTarget target, TargetPoints points)
    {
        if (target.IsProject && points.Organization?.Entity.ToDeletionNotice() is { } notice)
        {
            throw new TargetDeletedException(notice);
        }
    }

    // A restore needs a job the purge has not claimed yet: Pending, also past PurgeAfter (decision 17).
    private static void EnsureRestorable(DeletionEntity? job, string noun)
    {
        switch (job?.Status)
        {
            case null or DeletionStatus.Pending or DeletionStatus.Restored:
                return;

            case DeletionStatus.Purged:
                throw new NotFoundException($"The {noun} was purged.");

            default:
                throw new ConflictException($"The purge of the {noun} has started; it can no longer be restored.", ErrorCodes.DeletionInProgress);
        }
    }

    // The restore's change of the job: Restored, a receipt with its ttl. A job missing or already Restored (a stamp left by
    // an interrupted write) is not part of the batch; the stamp goes either way.
    private static void AddRestoredJob(AccessBatch batch, DeletionEntity? job, string? eTag, AccessCaller caller, DateTimeOffset now)
    {
        if (job is null || job.Status == DeletionStatus.Restored || eTag is null)
        {
            return;
        }

        batch.ReplaceJob(
            job with
            {
                Status = DeletionStatus.Restored,
                RestoredAt = now,
                RestoredBy = caller.Actor,
                LeaseUntil = null,
                TimeToLiveInSeconds = DeletionTiming.ReceiptTimeToLiveSeconds,
            },
            eTag);
    }

    private static AccountRole RoleOf(StoredAccessPoint? point, string accountId)
    {
        return point is null || point.Entity.IsStub()
            ? AccountRole.None
            : point.Entity.AccessMap.GetValueOrDefault(accountId, AccountRole.None);
    }

    private static void EnsureAttemptsLeft(int attempt, string noun)
    {
        if (attempt >= MaxAttempts)
        {
            throw new ConflictException($"The {noun} was changed concurrently, try again.", ErrorCodes.Conflict);
        }
    }

    private static string RestorableUntil(DateTimeOffset purgeAfter)
    {
        return string.Create(CultureInfo.InvariantCulture, $"Restorable until {purgeAfter:u}.");
    }

    // The job of a stamp whose job is missing (never expected: both are written in one batch), for an answer.
    private static DeletionEntity JobOf(AccessPointTarget target, AccessPointEntity point, AccessPointDeletionEntity stamp)
    {
        return new DeletionEntity
        {
            DeletionId = stamp.DeletionId,
            Kind = target.Kind,
            Organization = target.Organization,
            Project = target.Project,
            Key = target.Key,
            TargetCreatedAt = point.CreatedAt,
            TargetInstance = point.Instance,
            DeletedAt = stamp.DeletedAt,
            DeletedBy = stamp.DeletedBy,
            PurgeAfter = stamp.PurgeAfter,
            Status = DeletionStatus.Pending,
            NextAttemptAt = DeletionTiming.EarliestAttemptAt(stamp.DeletedAt, stamp.PurgeAfter),
        };
    }

    // "Delete now": the purge may start at once, though never before the settling time after the delete; a job already
    // due keeps its time.
    private DeletionEntity RequestPurge(DeletionEntity job, AccessCaller caller)
    {
        var now = _timeProvider.GetUtcNow();
        var wanted = DeletionTiming.EarliestAttemptAt(job.DeletedAt, now);

        return job with
        {
            PurgeRequestedAt = now,
            PurgeRequestedBy = caller.Actor,
            NextAttemptAt = wanted < job.NextAttemptAt ? wanted : job.NextAttemptAt,
        };
    }

    private void EnsureNotProtected(string accessPointKey)
    {
        if (_protection.IsProtected(accessPointKey, out var reason))
        {
            throw new ConflictException(reason, ErrorCodes.ExhibitionInUse);
        }
    }

    private bool IsRestorable(DeletionEntity job)
    {
        return job.Status == DeletionStatus.Pending && _timeProvider.GetUtcNow() < job.PurgeAfter;
    }

    // The job for a caller: CanRestore while it is Pending, before PurgeAfter, for a caller who may restore it and while
    // no ancestor is deleted; the details only for those who may manage it.
    private AccessPointDeletion ToAccessPointDeletion(DeletionEntity job, bool mayManage, bool isAncestorDeleted)
    {
        return job.ToAccessPointDeletion(
            canRestore: mayManage && !isAncestorDeleted && IsRestorable(job),
            withDetails: mayManage);
    }

    // The instance's copies of the state of the target and of its organization go at once, and with an organization those
    // of its projects (the keys of its job), which hold its stamp too; other instances follow within
    // DeletionTiming.StateCacheDuration.
    private void Evict(string organization, string? project, IReadOnlyList<string>? projectKeys = null)
    {
        _cache.Remove(CosmosDeletionStateReader.GetCacheKey(organization, null));

        if (project is not null)
        {
            _cache.Remove(CosmosDeletionStateReader.GetCacheKey(organization, project));
        }

        foreach (var projectKey in projectKeys ?? [])
        {
            _cache.Remove(CosmosDeletionStateReader.GetCacheKey(organization, projectKey[(organization.Length + 1)..]));
        }
    }

    private async Task<TargetPoints> ReadPointsAsync(string organization, string? project, CancellationToken cancellationToken)
    {
        var projectKey = project is null ? null : $"{organization}.{project}";
        var points = await AccessPointDocuments.ReadManyAsync(
            Core,
            projectKey is null ? [organization] : [organization, projectKey],
            _serializerOptions,
            cancellationToken);

        return new TargetPoints(
            points.GetValueOrDefault(organization),
            projectKey is null ? null : points.GetValueOrDefault(projectKey));
    }

    private async Task<(DeletionEntity? Job, string? ETag)> ReadJobAsync(string deletionId, CancellationToken cancellationToken)
    {
        return await Core.TryReadItemWithETagAsync(
            DeletionEntity.GetId(deletionId),
            new PartitionKey(Partition),
            stream => stream.DeserializeSystemTextJson<DeletionEntity>(_serializerOptions),
            cancellationToken: cancellationToken);
    }

    // Every project point of the organization, members or not, without the stubs of purged projects.
    private async Task<List<AccessPointEntity>> ListProjectPointsAsync(string organization, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Key) AND IS_DEFINED(c.AccessMap)")
            .WithParameter("@prefix", AccessPointDocuments.GetId($"{organization}."));
        var points = await QueryCoreAsync<AccessPointEntity>(query, cancellationToken);

        return points
            .Where(point => !point.IsStub())
            .OrderBy(point => point.Key, StringComparer.Ordinal)
            .ToList();
    }

    private async Task<List<T>> QueryCoreAsync<T>(QueryDefinition query, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        using var iterator = Core.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(Partition) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = await JsonSerializer.DeserializeAsync<QueryPage<T>>(response.Content, _serializerOptions, cancellationToken);
            items.AddRange(page?.Documents ?? []);
        }

        return items;
    }

    // An organization ("acme") or a project ("acme.web") as the lifecycle routes name it.
    private sealed record AccessPointTarget(string Organization, string? Project)
    {
        public bool IsProject => Project is not null;

        public string Key => Project is null ? Organization : $"{Organization}.{Project}";

        public DeletionTargetKind Kind => IsProject ? DeletionTargetKind.Project : DeletionTargetKind.Organization;

        public string Noun => IsProject ? $"project '{Key}'" : $"organization '{Key}'";

        public static AccessPointTarget Parse(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

            if (!TryParse(key, out var target))
            {
                throw new NotFoundException($"The access point '{key}' doesn't exist.");
            }

            return target;
        }

        public static bool TryParse(string? key, out AccessPointTarget target)
        {
            target = null!;

            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            var segments = key.Trim().Split('.', 2);

            if (segments.Any(string.IsNullOrWhiteSpace))
            {
                return false;
            }

            target = new AccessPointTarget(segments[0], segments.Length == 2 ? segments[1] : null);
            return true;
        }
    }

    // The organization's point and, for a project or a view, the project's point, as read for one attempt.
    private sealed record TargetPoints(StoredAccessPoint? Organization, StoredAccessPoint? Project);

    // The value of a deletion's access audit record.
    private sealed record DeletionValue(string DeletionId, DateTimeOffset PurgeAfter, IReadOnlyList<string>? Projects = null);

    private sealed record QueryPage<T>(List<T>? Documents);

    // One batch of core "access" that remembers which of its operations write an access point and which the job, so a
    // failure can be told by the status of the operation that failed (the others answer 424).
    private sealed class AccessBatch
    {
        private readonly TransactionalBatch _batch;
        private readonly List<int> _pointOperations = [];
        private int? _jobOperation;
        private int _count;

        public AccessBatch(Container core)
        {
            _batch = core.CreateTransactionalBatch(new PartitionKey(Partition));
        }

        public void ReplacePoint(AccessPointEntity point, string eTag)
        {
            _batch.ReplaceItem(point.Id, point, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag });
            _pointOperations.Add(_count++);
        }

        public void CreateJob(DeletionEntity job)
        {
            _batch.CreateItem(job);
            _jobOperation = _count++;
        }

        public void ReplaceJob(DeletionEntity job, string eTag)
        {
            _batch.ReplaceItem(job.Id, job, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag });
            _jobOperation = _count++;
        }

        public void CreateRecord(AccessAuditEntity record)
        {
            _batch.CreateItem(record);
            _count++;
        }

        public async Task<BatchOutcome> ExecuteAsync(string what, CancellationToken cancellationToken)
        {
            using var response = await _batch.ExecuteAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return BatchOutcome.Done;
            }

            if (_jobOperation is { } job && IsChanged(response, job))
            {
                return BatchOutcome.JobChanged;
            }

            if (_pointOperations.Any(operation => IsChanged(response, operation)))
            {
                return BatchOutcome.PointChanged;
            }

            response.ThrowIfFailed(what);
            return BatchOutcome.Done;
        }

        private static bool IsChanged(TransactionalBatchResponse response, int operation)
        {
            return operation < response.Count
                && response[operation].StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound;
        }
    }
}
