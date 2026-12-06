using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Deleting;

// The end of a purge. First the open jobs of the target's descendants become Purged (an ancestor's job is Purged only
// once none of them is left open); an organization then deletes its projects' points. Then one batch of core "access":
// the point becomes its stub (or, for a view, its tombstone goes), the job becomes a Purged receipt with its report, and
// the …Purged record is created. The stub keeps the name for DeletionTiming.NameRelease, so every cache keyed by the old
// target's name expires before a new target of the name can exist; an organization bound to a dedicated Managed HSM
// keeps it until an operator removes the binding.
public sealed partial class DeletionWorker
{
    private async Task FinalizeAccessPointAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        await SupersedeDescendantsAsync(context, cancellationToken);

        if (job.Kind == DeletionTargetKind.Organization)
        {
            await DeleteProjectPointsAsync(context, cancellationToken);
        }

        var isHeld = job.Kind == DeletionTargetKind.Organization && IsBoundToManagedHsm(job.Organization);
        var report = context.Report with
        {
            Projects = job.Kind == DeletionTargetKind.Project ? 1 : context.Report.Projects,
            Notes = isHeld ? [DeletionErrors.ManagedHsmBindingNote(job.Organization)] : context.Report.Notes,
        };

        for (var attempt = 1; ; attempt++)
        {
            var (point, pointETag) = await Core.TryReadItemWithETagAsync(
                AccessPointDocuments.GetId(job.Key),
                new PartitionKey(Partition),
                stream => stream.DeserializeSystemTextJson<AccessPointEntity>(_serializerOptions),
                cancellationToken: cancellationToken);
            var now = Now;
            var purged = context.Purged(now, report);
            var record = _audit.ForAccessPoint(job.Key, new AccessAuditChange(AccessAuditAction.AccessPointPurged, PurgeCaller(job))
            {
                NewValue = AccessAuditValues.Json(report),
                Detail = DeletionErrors.PurgeDetail(job.PurgeRequestedAt, job.PurgeAfter),
            });
            var batch = Core.CreateTransactionalBatch(new PartitionKey(Partition));
            var jobOperation = 0;

            if (point is not null && pointETag is not null)
            {
                batch.ReplaceItem(point.Id, Stub(point, job, now, isHeld), new TransactionalBatchItemRequestOptions { IfMatchEtag = pointETag });
                jobOperation = 1;
            }
            else
            {
                // Never expected: the point goes only with this batch. The receipt and the record are written anyway.
                _logger.LogWarning("The access point of the purge {DeletionId} is missing at its end.", job.DeletionId);
            }

            batch.ReplaceItem(purged.Id, purged, new TransactionalBatchItemRequestOptions { IfMatchEtag = context.ETag });
            batch.CreateItem(record);

            if (await ExecuteFinalBatchAsync(context, batch, jobOperation, attempt, job.Key, cancellationToken) is { } eTag)
            {
                context.Saved(purged, eTag, now);
                context.Report = report;
                context.Stage = DeletionStage.Done;
                EvictCaches(job, point);

                if (isHeld)
                {
                    _logger.LogWarning(
                        "The purged organization {Organization} is bound to a dedicated Managed HSM: its name stays reserved until an operator removes the binding.",
                        job.Organization);
                }

                return;
            }
        }
    }

    private async Task FinalizeViewAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        var view = job.View ?? throw new InvalidOperationException($"The view deletion {job.DeletionId} names no view.");
        var report = context.Report;

        for (var attempt = 1; ; attempt++)
        {
            var (point, pointETag) = await Core.TryReadItemWithETagAsync(
                AccessPointDocuments.GetId(job.Key),
                new PartitionKey(Partition),
                stream => stream.DeserializeSystemTextJson<AccessPointEntity>(_serializerOptions),
                cancellationToken: cancellationToken);
            var now = Now;
            var purged = context.Purged(now, report);
            var record = _audit.ForAccessPoint(job.Key, new AccessAuditChange(AccessAuditAction.ViewPurged, PurgeCaller(job))
            {
                Target = AccessAuditTarget.View(view),
                NewValue = AccessAuditValues.Json(report),
                Detail = DeletionErrors.PurgeDetail(job.PurgeRequestedAt, job.PurgeAfter),
            });
            var batch = Core.CreateTransactionalBatch(new PartitionKey(Partition));
            var jobOperation = 0;

            // The tombstone goes when it is the job's; the project's own stamp (a project deleted after the view) stays.
            if (point is not null && pointETag is not null && !point.IsStub()
                && point.DeletedViews?.GetValueOrDefault(view) is { } tombstone
                && string.Equals(tombstone.DeletionId, job.DeletionId, StringComparison.Ordinal))
            {
                var remaining = new Dictionary<string, ViewDeletionEntity>(point.DeletedViews, StringComparer.Ordinal);
                remaining.Remove(view);
                batch.ReplaceItem(point.Id, point with { DeletedViews = remaining.Count == 0 ? null : remaining }, new TransactionalBatchItemRequestOptions { IfMatchEtag = pointETag });
                jobOperation = 1;
            }

            batch.ReplaceItem(purged.Id, purged, new TransactionalBatchItemRequestOptions { IfMatchEtag = context.ETag });
            batch.CreateItem(record);

            if (await ExecuteFinalBatchAsync(context, batch, jobOperation, attempt, job.Key, cancellationToken) is { } eTag)
            {
                context.Saved(purged, eTag, now);
                context.Stage = DeletionStage.Done;
                EvictCaches(job, point);
                return;
            }
        }
    }

    // The new ETag of the job, or null when the point changed and the batch is tried again; a changed job means another
    // run took it over.
    private async Task<string?> ExecuteFinalBatchAsync(
        PurgeContext context,
        TransactionalBatch batch,
        int jobOperation,
        int attempt,
        string key,
        CancellationToken cancellationToken)
    {
        using var response = await batch.ExecuteAsync(cancellationToken);
        context.Charge(response.RequestCharge);

        if (response.IsSuccessStatusCode)
        {
            return response[jobOperation].ETag;
        }

        if (IsChanged(response, jobOperation))
        {
            throw new LeaseLostException();
        }

        if (jobOperation > 0 && IsChanged(response, 0) && attempt < MaxAttempts)
        {
            return null;
        }

        response.ThrowIfFailed($"Finalizing the purge of {key}");
        return null;
    }

    private static bool IsChanged(TransactionalBatchResponse response, int operation)
    {
        return operation < response.Count
            && response[operation].StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound;
    }

    // The …Purged record is the actor's who asked for the purge at once, else the system's.
    private static AccessCaller PurgeCaller(DeletionEntity job)
    {
        return new AccessCaller(job.PurgeRequestedBy ?? AuditActor.System);
    }

    // The stub of a purged point: its id, key and identity, the stamp with PurgedAt, and nothing it granted or configured.
    private static AccessPointEntity Stub(AccessPointEntity point, DeletionEntity job, DateTimeOffset now, bool isHeld)
    {
        var stamp = point.Deletion ?? new AccessPointDeletionEntity
        {
            DeletionId = job.DeletionId,
            DeletedAt = job.DeletedAt,
            DeletedBy = job.DeletedBy,
            PurgeAfter = job.PurgeAfter,
        };

        return new AccessPointEntity
        {
            Key = point.Key,
            AccessMap = new Dictionary<string, AccountRole>(),
            Deletion = stamp with { PurgedAt = now },
            CreatedAt = point.CreatedAt,
            Instance = point.Instance,
            TimeToLiveInSeconds = isHeld ? null : DeletionTiming.NameReleaseSeconds,
        };
    }

    // The open jobs of the target's descendants become Purged, superseded by this one: a project's view jobs, an
    // organization's project and view jobs. Repeating it finds only those still open.
    private async Task SupersedeDescendantsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status) "
                + "AND ARRAY_CONTAINS(@statuses, c.Status) AND c.Organization = @organization AND c.DeletionId != @self AND "
                + (job.Kind == DeletionTargetKind.Organization ? "c.Kind != @organizationKind" : "c.Kind = @viewKind AND c.Key = @key"))
            .WithParameter("@prefix", DeletionEntity.IdPrefix)
            .WithParameter("@statuses", OpenStatuses)
            .WithParameter("@organization", job.Organization)
            .WithParameter("@self", job.DeletionId)
            .WithParameter("@organizationKind", nameof(DeletionTargetKind.Organization))
            .WithParameter("@viewKind", nameof(DeletionTargetKind.View))
            .WithParameter("@key", job.Key);
        var descendants = await QueryCoreAsync<DeletionEntity>(query, context.Run.Pacer, cancellationToken);

        foreach (var descendant in descendants)
        {
            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                var (current, eTag) = await ReadJobAsync(descendant.DeletionId, cancellationToken);

                if (current is null || eTag is null || current.IsTerminal)
                {
                    break;
                }

                if (await TryReplaceJobAsync(Superseded(current, job.DeletionId), eTag, context.Run.Pacer, cancellationToken) is not null)
                {
                    _logger.LogInformation(
                        "The deletion {DeletionId} of {Key} is purged with the deletion {SupersededBy}.",
                        current.DeletionId,
                        current.Key,
                        job.DeletionId);
                    break;
                }

                if (attempt == MaxAttempts)
                {
                    throw new InvalidOperationException($"The deletion {current.DeletionId} kept changing while its ancestor's purge ended.");
                }
            }
        }

        if (descendants.Count > 0)
        {
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // An organization's project points, stubs included, in batches of at most 100; a point gone already is skipped. The
    // report counts the projects that were not stubs (a purged project was counted by its own purge).
    private async Task DeleteProjectPointsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                $"SELECT TOP {MaxBatchOperations} c.id, IS_DEFINED(c.Deletion.PurgedAt) AS IsStub FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Key) AND IS_DEFINED(c.AccessMap)")
            .WithParameter("@prefix", AccessPointDocuments.GetId($"{context.Organization}."));

        while (true)
        {
            var points = await QueryCoreAsync<ProjectPointRow>(query, context.Run.Pacer, cancellationToken);

            if (points.Count == 0)
            {
                return;
            }

            await DeleteBatchAsync(
                context,
                Core,
                new PartitionKey(Partition),
                points.Select(point => point.Id).ToList(),
                deleted =>
                {
                    var projects = points.Count(point => !point.IsStub && deleted.Contains(point.Id, StringComparer.Ordinal));
                    context.Report = context.Report with { Projects = context.Report.Projects + projects };
                },
                cancellationToken);
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // At the start of every run: the stubs of organizations a Managed HSM binding held get their ttl once the binding is
    // gone, so the name is released then.
    private async Task ReleaseNamesAsync(PurgeRun run, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Key) AND IS_DEFINED(c.Deletion.PurgedAt) AND (NOT IS_DEFINED(c.ttl) OR IS_NULL(c.ttl))")
            .WithParameter("@prefix", AccessPointEntity.IdPrefix);
        using var iterator = Core.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(Partition) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            await run.Pacer.SpendAsync(response.Headers.RequestCharge, cancellationToken);
            using var document = await JsonDocument.ParseAsync(response.Content, cancellationToken: cancellationToken);

            if (!document.RootElement.TryGetProperty("Documents", out var documents))
            {
                continue;
            }

            foreach (var item in documents.EnumerateArray())
            {
                var stub = item.Deserialize<AccessPointEntity>(_serializerOptions);
                var eTag = item.TryGetProperty("_etag", out var value) ? value.GetString() : null;

                if (stub is null || eTag is null || IsBoundToManagedHsm(CosmosDeletionStateReader.OrganizationOf(stub.Key)))
                {
                    continue;
                }

                using var released = await Core.CreateTransactionalBatch(new PartitionKey(Partition))
                    .ReplaceItem(stub.Id, stub with { TimeToLiveInSeconds = DeletionTiming.NameReleaseSeconds }, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag })
                    .ExecuteAsync(cancellationToken);
                await run.Pacer.SpendAsync(released.RequestCharge, cancellationToken);

                if (released.IsSuccessStatusCode)
                {
                    _logger.LogInformation("The name of the purged {Key} is released: no Managed HSM binding holds it anymore.", stub.Key);
                }
                else if (released.StatusCode is not (HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound))
                {
                    released.ThrowIfFailed($"Releasing the name of the purged {stub.Key}");
                }
            }
        }
    }

    // Whether a dedicated Managed HSM is bound to the organization by its name (KeyValues:Protection:OrganizationManagedHsms).
    private bool IsBoundToManagedHsm(string organization)
    {
        return _keyValueOptions.Value.Protection.OrganizationManagedHsms.Any(entry =>
            string.Equals(entry.Key, organization, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Value));
    }

    // The instance's copies of the target's deletion state and of its previews go at once; other instances follow
    // within their cache times, all shorter than the stub's life.
    private void EvictCaches(DeletionEntity job, AccessPointEntity? point)
    {
        _cache.Remove(CosmosDeletionStateReader.GetCacheKey(job.Organization, null));

        if (job.Kind != DeletionTargetKind.Organization)
        {
            _cache.Remove(CosmosDeletionStateReader.GetCacheKey(job.Organization, job.Project ?? ProjectOf(job.Key)));
        }

        if (point is not null)
        {
            _cache.Remove(CosmosDeletionService.GetPreviewCacheKey(job.Key, point, job.Kind == DeletionTargetKind.View ? job.View : null));
        }
    }

    private sealed record ProjectPointRow(string Id, bool IsStub);
}
