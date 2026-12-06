using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Deleting;

// The reads of deletions: the receipt of one deletion (the deep link of a deleted target, sform's --wait) and the open
// deletions an account may restore or purge. A receipt belongs to the target it deleted: it is shown to the members of a
// later target of the same name never, since the job keeps the identity (CreatedAt, Instance) of the deleted point.
public partial class CosmosDeletionService
{
    // The jobs among the items of the partition access: the id prefix alone is not a type.
    private const string JobFilter = "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status)";

    private static readonly string[] OpenStatuses =
    [
        nameof(DeletionStatus.Pending),
        nameof(DeletionStatus.Purging),
        nameof(DeletionStatus.Failed),
    ];

    public async Task<AccessPointDeletion?> GetAccessPointDeletionAsync(string accessPointKey, string? deletionId, string actorId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        if (!AccessPointTarget.TryParse(accessPointKey, out var target))
        {
            return null;
        }

        var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
        var organizationStamp = target.IsProject ? points.Organization?.Entity.Deletion : null;
        DeletionEntity? job;

        if (organizationStamp is not null)
        {
            // Ancestor first: a project of a deleted organization answers with the organization's deletion.
            (job, _) = await ReadJobAsync(organizationStamp.DeletionId, cancellationToken);
        }
        else if (deletionId is not null)
        {
            job = IsDeletionId(deletionId) ? (await ReadJobAsync(deletionId, cancellationToken)).Job : null;

            if (job is not null && (job.Kind == DeletionTargetKind.View || !string.Equals(job.Key, target.Key, StringComparison.Ordinal)))
            {
                job = null;
            }
        }
        else
        {
            job = await FindLatestJobAsync(target.Key, view: null, cancellationToken);
        }

        if (job is null)
        {
            return null;
        }

        var point = job.Kind == DeletionTargetKind.Organization ? points.Organization : points.Project;
        var isSameTarget = IsSameTarget(job, point?.Entity);
        var isActor = IsActorOf(job, actorId);

        // Who acted reads the deletion at any time, but its details (Projects, Progress, Report) only while they may still
        // restore or purge the target, as everyone else.
        var mayManage = isSameTarget && MayManage(job, actorId, points.Organization?.Entity, points.Project?.Entity);

        // The members of the target and the Owners of its organization by the account, as the routes check them.
        var account = await Core.TryReadItemAsync(
            actorId,
            new PartitionKey(Partition),
            stream => stream.DeserializeSystemTextJson<AccountEntity>(_serializerOptions),
            cancellationToken: cancellationToken);
        var isMember = account?.AccessMap.GetValueOrDefault(target.Key, AccountRole.None) > AccountRole.None;
        var isOrganizationOwner = account?.AccessMap.GetValueOrDefault(target.Organization, AccountRole.None) == AccountRole.Owner;

        // The purge's Accounts stage removes the keys from the accounts before Sweep and Finalize; the points keep their
        // Owners until Finalize stubs them in the batch that makes the job Purged, so who may manage the target reads it
        // until then (sform's --wait takes a 404 for the end of the purge).
        if (!isActor && !mayManage && !(isSameTarget && (isMember || isOrganizationOwner)))
        {
            return null;
        }

        return job.ToAccessPointDeletion(
            canRestore: mayManage && IsRestorable(job) && !IsAncestorDeleted(job, points.Organization?.Entity),
            withDetails: mayManage);
    }

    public async Task<IReadOnlyList<AccessPointDeletion>> GetDeletionsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        var account = await Core.TryReadItemAsync(
            accountId,
            new PartitionKey(Partition),
            stream => stream.DeserializeSystemTextJson<AccountEntity>(_serializerOptions),
            cancellationToken: cancellationToken)
            ?? throw new NotFoundException($"The account '{accountId}' doesn't exist.");

        // The organizations where the account owns the organization or a project; the points decide below.
        var organizations = account.AccessMap
            .Where(pair => pair.Value == AccountRole.Owner)
            .Select(pair => OrganizationOf(pair.Key))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (organizations.Count == 0)
        {
            return [];
        }

        var query = new QueryDefinition(
                $"{JobFilter} AND c.Kind != @view AND ARRAY_CONTAINS(@statuses, c.Status) AND ARRAY_CONTAINS(@organizations, c.Organization)")
            .WithParameter("@prefix", DeletionEntity.IdPrefix)
            .WithParameter("@view", nameof(DeletionTargetKind.View))
            .WithParameter("@statuses", OpenStatuses)
            .WithParameter("@organizations", organizations);
        var jobs = await QueryCoreAsync<DeletionEntity>(query, cancellationToken);

        if (jobs.Count == 0)
        {
            return [];
        }

        var points = await AccessPointDocuments.ReadManyAsync(
            Core,
            jobs.Select(job => job.Organization).Concat(jobs.Select(job => job.Key)),
            _serializerOptions,
            cancellationToken);

        return jobs
            .Where(job =>
            {
                var organization = points.GetValueOrDefault(job.Organization)?.Entity;
                var project = job.Kind == DeletionTargetKind.Project ? points.GetValueOrDefault(job.Key)?.Entity : null;
                var point = job.Kind == DeletionTargetKind.Organization ? organization : project;
                return IsSameTarget(job, point) && MayManage(job, accountId, organization, project);
            })
            .OrderByDescending(job => job.DeletedAt)
            .ThenByDescending(job => job.DeletionId, StringComparer.Ordinal)
            .Select(job => job.ToAccessPointDeletion(
                canRestore: IsRestorable(job) && !IsAncestorDeleted(job, points.GetValueOrDefault(job.Organization)?.Entity),
                withDetails: true))
            .ToList();
    }

    public async Task<ViewDeletion?> GetViewDeletionAsync(string organization, string project, string view, string? deletionId, CancellationToken cancellationToken = default)
    {
        var target = ViewTarget.Create(organization, project, view);
        var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
        DeletionEntity? job;

        if (deletionId is not null)
        {
            job = IsDeletionId(deletionId) ? (await ReadJobAsync(deletionId, cancellationToken)).Job : null;

            if (job is not null
                && (job.Kind != DeletionTargetKind.View
                    || !string.Equals(job.Key, target.ProjectKey, StringComparison.Ordinal)
                    || !string.Equals(job.View, target.View, StringComparison.Ordinal)))
            {
                job = null;
            }
        }
        else
        {
            job = await FindLatestJobAsync(target.ProjectKey, target.View, cancellationToken);
        }

        // The job of a view keeps its project's identity: a later project of the same name never reads it.
        if (job is null || !IsSameTarget(job, points.Project?.Entity))
        {
            return null;
        }

        // The route checks the caller's role on the project before it asks; the service has no caller here.
        var isAncestorDeleted = points.Organization?.Entity.Deletion is not null || points.Project?.Entity.Deletion is not null;
        return job.ToViewDeletion(canRestore: !isAncestorDeleted && IsRestorable(job), withDetails: true);
    }

    // A job and the point it deleted (for a view its project's point) are the same target while the point carries the
    // job's stamp (a stub of its purge included) or the identity the job recorded: CreatedAt and Instance, both absent
    // on points created before they were recorded. A later target of the same name has another identity.
    private static bool IsSameTarget(DeletionEntity job, AccessPointEntity? point)
    {
        if (point is null)
        {
            return false;
        }

        if (string.Equals(point.Deletion?.DeletionId, job.DeletionId, StringComparison.Ordinal))
        {
            return true;
        }

        return point.CreatedAt == job.TargetCreatedAt
            && string.Equals(point.Instance, job.TargetInstance, StringComparison.Ordinal);
    }

    private static bool IsActorOf(DeletionEntity job, string actorId)
    {
        return IsAccount(job.DeletedBy, actorId) || IsAccount(job.PurgeRequestedBy, actorId);
    }

    private static bool IsAccount(AuditActor? actor, string accountId)
    {
        return actor is { Kind: AuditActorKind.Account } && string.Equals(actor.Id, accountId, StringComparison.Ordinal);
    }

    // Who may restore or purge the job's target, by the access points: the organization's Owners, and for a project
    // also its own Owners.
    private static bool MayManage(DeletionEntity job, string accountId, AccessPointEntity? organization, AccessPointEntity? project)
    {
        if (organization is not null && !organization.IsStub()
            && organization.AccessMap.GetValueOrDefault(accountId, AccountRole.None) == AccountRole.Owner)
        {
            return true;
        }

        return job.Kind == DeletionTargetKind.Project
            && project is not null
            && !project.IsStub()
            && project.AccessMap.GetValueOrDefault(accountId, AccountRole.None) == AccountRole.Owner;
    }

    // A project's deletion cannot be restored while its organization is deleted (ancestor first).
    private static bool IsAncestorDeleted(DeletionEntity job, AccessPointEntity? organization)
    {
        return job.Kind != DeletionTargetKind.Organization && organization?.Deletion is not null;
    }

    // A deletion id is a Guid in its "N" form; anything else names no job.
    private static bool IsDeletionId(string deletionId)
    {
        return deletionId.Length == 32 && deletionId.All(char.IsAsciiHexDigitLower);
    }

    private static string OrganizationOf(string key)
    {
        var separator = key.IndexOf('.', StringComparison.Ordinal);
        return separator < 0 ? key : key[..separator];
    }

    // The newest job of an access point (an organization's or a project's) or of a view of a project. A key has few jobs,
    // so they are sorted here rather than by an index.
    private async Task<DeletionEntity?> FindLatestJobAsync(string key, string? view, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                view is null
                    ? $"{JobFilter} AND c.Key = @key AND c.Kind != @view"
                    : $"{JobFilter} AND c.Key = @key AND c.Kind = @view AND c.View = @name")
            .WithParameter("@prefix", DeletionEntity.IdPrefix)
            .WithParameter("@key", key)
            .WithParameter("@view", nameof(DeletionTargetKind.View))
            .WithParameter("@name", view);
        var jobs = await QueryCoreAsync<DeletionEntity>(query, cancellationToken);

        return jobs
            .OrderByDescending(job => job.DeletedAt)
            .ThenByDescending(job => job.DeletionId, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
