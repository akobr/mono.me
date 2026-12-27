using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Deleting;

// The purge of deleted organizations, projects and views (docs/Platform/Storyteller/access.md#deletion), run by a timer
// every minute; timers run as one instance per deployment, so one purge runs at a time and the budget of request units
// is the deployment's. A run releases the names of stubs a Managed HSM binding held, then takes the due jobs one by one,
// organizations first: it checks each against its target, claims it with its ETag and runs its stages from the stage and
// cursor it stored, saving a checkpoint after every batch. A run that ends its slice leaves the job to the next minute's
// run; a run that fails records the failure and a time to try again; a run that crashes leaves a lease that expires.
//
// A Purging job tells how its last run ended by NextAttemptAt: a run that stopped on its own (the end of its slice, a
// cancellation) saves NextAttemptAt = LeaseUntil, the time the next run may take it; a run that crashed leaves the
// NextAttemptAt of its claim, before its lease.
public sealed partial class DeletionWorker : IDeletionWorker
{
    private const string Partition = AccessPointEntity.Partition;

    // A transactional batch holds at most 100 operations; a page of a query at most this many items.
    private const int MaxBatchOperations = 100;
    private const int PageSize = 500;

    // A batch that Cosmos DB throttles waits as long as it asks (or a second) and is repeated this many times at most.
    private const int MaxThrottledRetries = 10;

    // A concurrent change of an access point or an account moves its ETag: read again and try once more, up to this many
    // times.
    private const int MaxAttempts = 3;

    private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(1);

    private static readonly string[] OpenStatuses =
    [
        nameof(DeletionStatus.Pending),
        nameof(DeletionStatus.Purging),
        nameof(DeletionStatus.Failed),
    ];

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly DeletionOptions _options;
    private readonly IOptions<KeyValueOptions> _keyValueOptions;
    private readonly IAccessService _access;
    private readonly IMemoryCache _cache;
    private readonly IReadOnlyList<IKeyEncryptionKeyEraser> _erasers;
    private readonly IDeletionProtection _protection;
    private readonly TimeProvider _timeProvider;
    private readonly AccessAuditRecords _audit;
    private readonly IInvitationSender? _invitationSender;
    private readonly IViewArchiveStorage? _archives;
    private readonly ILogger<DeletionWorker> _logger;

    public DeletionWorker(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        IOptions<DeletionOptions> options,
        IOptions<KeyValueOptions> keyValueOptions,
        IAccessService access,
        IMemoryCache cache,
        IEnumerable<IKeyEncryptionKeyEraser> erasers,
        IDeletionProtection? protection = null,
        TimeProvider? timeProvider = null,
        AccessAuditRecords? audit = null,
        IInvitationSender? invitationSender = null,
        IViewArchiveStorage? archives = null,
        ILogger<DeletionWorker>? logger = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _options = options.Value;
        _keyValueOptions = keyValueOptions;
        _access = access;
        _cache = cache;
        _erasers = erasers.ToList();
        _protection = protection ?? NoDeletionProtection.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _audit = audit ?? AccessAuditRecords.Default;
        _invitationSender = invitationSender;
        _archives = archives;
        _logger = logger ?? NullLogger<DeletionWorker>.Instance;
    }

    // What the checks before a claim decided about a job.
    private enum Verdict
    {
        // The target carries the job's stamp: the purge may run.
        Proceed,

        // The target exists without the job's stamp: it was restored (and maybe deleted again).
        Stale,

        // An ancestor's purge removed the target.
        Superseded,

        // The deployment protects the target (the exhibition).
        Protected,
    }

    private Container Core => _repositoryProvider.GetCore().Container;

    private DateTimeOffset Now => _timeProvider.GetUtcNow();

    public async Task<int> RunAsync(TimeSpan slice, CancellationToken cancellationToken = default)
    {
        var started = Now;
        var run = new PurgeRun(
            started + (slice > TimeSpan.Zero ? slice : TimeSpan.Zero),
            new RequestUnitPacer(_options.MaxRequestUnitsPerSecond, _timeProvider));

        try
        {
            await ReleaseNamesAsync(run, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The names wait for the next run; the purges go on.
            _logger.LogWarning(exception, "Releasing the names of purged organizations failed.");
        }

        var open = await ListOpenJobsAsync(run, cancellationToken);
        var now = Now;
        var due = open
            .Where(job => IsDue(job, now))
            .OrderBy(job => job.Kind == DeletionTargetKind.Organization ? 0 : 1)
            .ThenBy(job => DueAt(job))
            .ThenBy(job => job.DeletionId, StringComparer.Ordinal)
            .ToList();
        var worked = 0;

        foreach (var job in due)
        {
            if (Now >= run.Deadline || run.IsTakenOver)
            {
                break;
            }

            if (WaitsForAncestor(job, open, now))
            {
                _logger.LogDebug("The purge {DeletionId} of {Key} waits for the purge of its ancestor.", job.DeletionId, job.Key);
                continue;
            }

            try
            {
                if (await ProcessAsync(job.DeletionId, run, cancellationToken))
                {
                    worked++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Not even the failure could be saved: the job keeps its lease, and the run after it expires counts it as
                // a failed attempt.
                _logger.LogError(exception, "The purge {DeletionId} of {Key} stopped without saving its state.", job.DeletionId, job.Key);
            }
        }

        if (worked > 0)
        {
            _logger.LogInformation(
                "The purge run worked on {Jobs} deletions and spent {RequestCharge:F1} RU in {Seconds:F0} s.",
                worked,
                run.Pacer.TotalCharge,
                (Now - started).TotalSeconds);
        }

        return worked;
    }

    // A job the worker may take now: Pending or Failed once NextAttemptAt has come, Purging once its lease has expired.
    private static bool IsDue(DeletionEntity job, DateTimeOffset now)
    {
        return job.Status switch
        {
            DeletionStatus.Pending or DeletionStatus.Failed => job.NextAttemptAt <= now,
            DeletionStatus.Purging => job.LeaseUntil is not { } lease || lease <= now,
            _ => false,
        };
    }

    private static DateTimeOffset DueAt(DeletionEntity job)
    {
        return job.Status == DeletionStatus.Purging ? job.LeaseUntil ?? job.NextAttemptAt : job.NextAttemptAt;
    }

    // A run that crashed: its lease expired, and it never saved a time for the next run (see the class's comment).
    private static bool IsAbandoned(DeletionEntity job)
    {
        return job.Status == DeletionStatus.Purging && job.LeaseUntil is { } lease && job.NextAttemptAt < lease;
    }

    // A project's or a view's job waits while its organization's job runs or is due, and a view's job while its project's
    // does: the ancestor's purge removes the target anyway and supersedes the job.
    private static bool WaitsForAncestor(DeletionEntity job, IReadOnlyList<DeletionEntity> open, DateTimeOffset now)
    {
        if (job.Kind == DeletionTargetKind.Organization)
        {
            return false;
        }

        return open.Any(other =>
            !string.Equals(other.DeletionId, job.DeletionId, StringComparison.Ordinal)
            && (other.Status == DeletionStatus.Purging || IsDue(other, now))
            && ((other.Kind == DeletionTargetKind.Organization && string.Equals(other.Organization, job.Organization, StringComparison.Ordinal))
                || (job.Kind == DeletionTargetKind.View && other.Kind == DeletionTargetKind.Project && string.Equals(other.Key, job.Key, StringComparison.Ordinal))));
    }

    private static string ProjectOf(string projectKey)
    {
        return projectKey.Split('.', 2)[1];
    }

    // Takes one job: the checks before its claim, the claim, and its stages. False when another run or a restore got there
    // first, or the job is no longer due.
    private async Task<bool> ProcessAsync(string deletionId, PurgeRun run, CancellationToken cancellationToken)
    {
        var (job, eTag) = await ReadJobAsync(deletionId, cancellationToken);
        var now = Now;

        if (job is null || eTag is null || job.IsTerminal || !IsDue(job, now))
        {
            return false;
        }

        if (IsAbandoned(job))
        {
            return await RecordAbandonedRunAsync(job, eTag, cancellationToken);
        }

        var (verdict, detail) = await CheckTargetAsync(job, run, cancellationToken);

        switch (verdict)
        {
            case Verdict.Stale:
                return await CloseStaleAsync(job, eTag, cancellationToken);

            case Verdict.Superseded:
                return await CloseSupersededAsync(job, eTag, detail, cancellationToken);

            case Verdict.Protected:
                return await HoldProtectedAsync(job, eTag, detail!, cancellationToken);
        }

        var claimed = job with
        {
            Status = DeletionStatus.Purging,
            Stage = DeletionStages.Resume(job.Kind, job.Stage),
            StartedAt = job.StartedAt ?? now,
            LeaseUntil = now + DeletionTiming.Lease,
            Projects = job.Kind == DeletionTargetKind.Organization && job.StartedAt is null
                ? await ListProjectsAtStartAsync(job, run, cancellationToken)
                : job.Projects,
        };
        var claimedETag = await TryReplaceJobAsync(claimed, eTag, run.Pacer, cancellationToken);

        if (claimedETag is null)
        {
            _logger.LogInformation("The purge {DeletionId} of {Key} was taken or restored before its claim.", job.DeletionId, job.Key);
            return false;
        }

        _logger.LogInformation(
            "The purge {DeletionId} of the {Kind} {Key} runs from the stage {Stage}.",
            job.DeletionId,
            job.Kind,
            job.Key,
            claimed.Stage);

        await PurgeAsync(new PurgeContext(claimed, claimedETag, run, now), cancellationToken);
        return true;
    }

    // Runs the stages of a claimed job and saves where it stopped.
    private async Task PurgeAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        try
        {
            while (context.Stage != DeletionStage.Done)
            {
                await RunStageAsync(context, cancellationToken);

                // Finalize stores the job as Purged in its own batch.
                if (context.Stage == DeletionStage.Done)
                {
                    break;
                }

                context.Stage = DeletionStages.Next(context.Job.Kind, context.Stage);
                context.Cursor = PurgeCursor.Start;
                context.Progressed();
                await SaveProgressAsync(context, cancellationToken);
            }

            _logger.LogInformation(
                "The purge {DeletionId} of the {Kind} {Key} is done: {Machines} machines, {Credentials} credentials, {Items} items, {Keys} keys, {Archives} archives, {Invitations} invitations, {Accounts} accounts, {RequestCharge:F1} RU.",
                context.Job.DeletionId,
                context.Job.Kind,
                context.Job.Key,
                context.Report.Machines,
                context.Report.Credentials,
                context.Report.Items.Values.Sum(),
                context.Report.Keys,
                context.Report.Archives,
                context.Report.Invitations,
                context.Report.Accounts,
                context.Report.RequestCharge);
        }
        catch (SliceEndedException)
        {
            // The next minute's run resumes the job at once.
            var now = Now;

            if (await TrySaveAsync(context, context.Checkpoint(leaseUntil: now, nextAttemptAt: now)))
            {
                _logger.LogInformation(
                    "The purge {DeletionId} of {Key} paused at the stage {Stage} at the end of its slice.",
                    context.Job.DeletionId,
                    context.Job.Key,
                    context.Stage);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var resumeAt = Now + DeletionTiming.CancelledLease;

            if (await TrySaveAsync(context, context.Checkpoint(leaseUntil: resumeAt, nextAttemptAt: resumeAt)))
            {
                _logger.LogInformation("The purge {DeletionId} of {Key} was cancelled at the stage {Stage}.", context.Job.DeletionId, context.Job.Key, context.Stage);
            }

            throw;
        }
        catch (LeaseLostException)
        {
            TakenOver(context);
        }
        catch (Exception exception)
        {
            var failed = context.Failure(exception, Now);
            _logger.LogWarning(
                exception,
                "The purge {DeletionId} of {Key} failed at the stage {Stage} ({Attempts} in a row); it is tried again at {NextAttemptAt}.",
                context.Job.DeletionId,
                context.Job.Key,
                context.Stage,
                failed.Attempts,
                failed.NextAttemptAt);
            await TrySaveAsync(context, failed);
        }
    }

    // The last save of a run's job, whatever the run's token says; false when another run took the job over.
    private async Task<bool> TrySaveAsync(PurgeContext context, DeletionEntity job)
    {
        try
        {
            await SaveAsync(context, job, CancellationToken.None);
            return true;
        }
        catch (LeaseLostException)
        {
            TakenOver(context);
            return false;
        }
    }

    // A save lost the job's ETag: another run took the job over, and this run stops.
    private void TakenOver(PurgeContext context)
    {
        context.Run.IsTakenOver = true;
        _logger.LogWarning("The purge {DeletionId} of {Key} was taken over by another run; this run stops.", context.Job.DeletionId, context.Job.Key);
    }

    // A Purging job whose run crashed: a failed attempt with its backoff, so a crash that repeats does not loop every few
    // minutes. The next run after the backoff resumes it from its checkpoint.
    private async Task<bool> RecordAbandonedRunAsync(DeletionEntity job, string eTag, CancellationToken cancellationToken)
    {
        var now = Now;
        var attempts = job.Attempts + 1;
        var failed = job with
        {
            Status = DeletionStatus.Failed,
            Attempts = attempts,
            LastError = DeletionErrors.PreviousRunDidNotFinish,
            NextAttemptAt = DeletionBackoff.NextAttemptAt(now, attempts),
            LeaseUntil = null,
        };

        if (await TryReplaceJobAsync(failed, eTag, pacer: null, cancellationToken) is null)
        {
            return false;
        }

        _logger.LogWarning(
            "The previous run of the purge {DeletionId} of {Key} did not finish ({Attempts} in a row); it is tried again at {NextAttemptAt}.",
            job.DeletionId,
            job.Key,
            attempts,
            failed.NextAttemptAt);
        return true;
    }

    // The checks of a job against its target, read fresh: its organization's point, and its project's point for a project
    // or a view. The ancestor first: a target an ancestor's purge removed is superseded, whatever else it carries.
    private async Task<(Verdict Verdict, string? Detail)> CheckTargetAsync(DeletionEntity job, PurgeRun run, CancellationToken cancellationToken)
    {
        var projectKey = job.Kind == DeletionTargetKind.Organization ? null : job.Key;
        var points = await AccessPointDocuments.ReadManyAsync(
            Core,
            projectKey is null ? [job.Organization] : [job.Organization, projectKey],
            _serializerOptions,
            cancellationToken);
        var organization = points.GetValueOrDefault(job.Organization)?.Entity;
        var project = projectKey is null ? null : points.GetValueOrDefault(projectKey)?.Entity;

        if (job.Kind != DeletionTargetKind.Organization && (organization is null || organization.IsStub()))
        {
            return (Verdict.Superseded, organization?.Deletion?.DeletionId
                ?? await FindPurgedDeletionIdAsync(job.Organization, run, cancellationToken));
        }

        var own = job.Kind == DeletionTargetKind.Organization ? organization : project;

        if (own is null || own.IsStub())
        {
            var by = own?.Deletion?.DeletionId ?? await FindPurgedDeletionIdAsync(job.Key, run, cancellationToken);
            return (Verdict.Superseded, string.Equals(by, job.DeletionId, StringComparison.Ordinal) ? null : by);
        }

        var stamp = job.Kind == DeletionTargetKind.View
            ? own.DeletedViews?.GetValueOrDefault(job.View ?? string.Empty)?.DeletionId
            : own.Deletion?.DeletionId;

        if (!string.Equals(stamp, job.DeletionId, StringComparison.Ordinal))
        {
            return (Verdict.Stale, null);
        }

        if (job.Kind != DeletionTargetKind.View && _protection.IsProtected(job.Key, out var reason))
        {
            return (Verdict.Protected, reason);
        }

        return (Verdict.Proceed, null);
    }

    // The target exists without the job's stamp: the job is a receipt of a deletion that was undone.
    private async Task<bool> CloseStaleAsync(DeletionEntity job, string eTag, CancellationToken cancellationToken)
    {
        var restored = job with
        {
            Status = DeletionStatus.Restored,
            RestoredAt = job.RestoredAt ?? Now,
            LeaseUntil = null,
            TimeToLiveInSeconds = DeletionTiming.ReceiptTimeToLiveSeconds,
        };

        if (await TryReplaceJobAsync(restored, eTag, pacer: null, cancellationToken) is null)
        {
            return false;
        }

        _logger.LogInformation("The deletion {DeletionId} of {Key} no longer applies: its target was restored.", job.DeletionId, job.Key);
        return true;
    }

    private async Task<bool> CloseSupersededAsync(DeletionEntity job, string eTag, string? supersededBy, CancellationToken cancellationToken)
    {
        if (await TryReplaceJobAsync(Superseded(job, supersededBy), eTag, pacer: null, cancellationToken) is null)
        {
            return false;
        }

        _logger.LogInformation(
            "The deletion {DeletionId} of {Key} is purged with its ancestor ({SupersededBy}).",
            job.DeletionId,
            job.Key,
            supersededBy);
        return true;
    }

    // A protected target: nothing is removed. A job that has not started stays Pending, and so restorable; one that has
    // started is Failed. Both are looked at again a day later.
    private async Task<bool> HoldProtectedAsync(DeletionEntity job, string eTag, string reason, CancellationToken cancellationToken)
    {
        var held = job with
        {
            Status = job.Status == DeletionStatus.Pending ? DeletionStatus.Pending : DeletionStatus.Failed,
            LastError = DeletionErrors.Truncate(reason),
            NextAttemptAt = Now + _protection.GetRetryDelay(job.Key),
            LeaseUntil = null,
        };

        if (await TryReplaceJobAsync(held, eTag, pacer: null, cancellationToken) is null)
        {
            return false;
        }

        _logger.LogWarning("The purge {DeletionId} of {Key} waits: the deployment protects its target.", job.DeletionId, job.Key);
        return true;
    }

    private DeletionEntity Superseded(DeletionEntity job, string? supersededBy)
    {
        return job with
        {
            Status = DeletionStatus.Purged,
            SupersededBy = supersededBy,
            CompletedAt = Now,
            LeaseUntil = null,
            TimeToLiveInSeconds = DeletionTiming.ReceiptTimeToLiveSeconds,
        };
    }

    // An organization's projects when its purge starts: those found at the delete and those found now, without the stubs
    // of projects purged before.
    private async Task<List<string>> ListProjectsAtStartAsync(DeletionEntity job, PurgeRun run, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT VALUE c.Key FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Key) AND IS_DEFINED(c.AccessMap) AND NOT IS_DEFINED(c.Deletion.PurgedAt)")
            .WithParameter("@prefix", AccessPointDocuments.GetId($"{job.Organization}."));
        var found = await QueryCoreAsync<string>(query, run.Pacer, cancellationToken);

        return (job.Projects ?? [])
            .Concat(found)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
    }

    // The newest Purged deletion of an access point, for a job whose target its purge removed without leaving a stub.
    private async Task<string?> FindPurgedDeletionIdAsync(string key, PurgeRun run, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status) AND c.Key = @key AND c.Status = @purged AND c.Kind != @view")
            .WithParameter("@prefix", DeletionEntity.IdPrefix)
            .WithParameter("@key", key)
            .WithParameter("@purged", nameof(DeletionStatus.Purged))
            .WithParameter("@view", nameof(DeletionTargetKind.View));
        var jobs = await QueryCoreAsync<DeletionEntity>(query, run.Pacer, cancellationToken);

        return jobs
            .OrderByDescending(job => job.DeletedAt)
            .Select(job => job.DeletionId)
            .FirstOrDefault();
    }

    private async Task<List<DeletionEntity>> ListOpenJobsAsync(PurgeRun run, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status) AND ARRAY_CONTAINS(@statuses, c.Status)")
            .WithParameter("@prefix", DeletionEntity.IdPrefix)
            .WithParameter("@statuses", OpenStatuses);
        return await QueryCoreAsync<DeletionEntity>(query, run.Pacer, cancellationToken);
    }

    private async Task<(DeletionEntity? Job, string? ETag)> ReadJobAsync(string deletionId, CancellationToken cancellationToken)
    {
        return await Core.TryReadItemWithETagAsync(
            DeletionEntity.GetId(deletionId),
            new PartitionKey(Partition),
            stream => stream.DeserializeSystemTextJson<DeletionEntity>(_serializerOptions),
            cancellationToken: cancellationToken);
    }

    // Saves the job of a running purge with the ETag of its last save; a lost ETag means another run took it over.
    private async Task SaveAsync(PurgeContext context, DeletionEntity job, CancellationToken cancellationToken)
    {
        var eTag = await TryReplaceJobAsync(job, context.ETag, context.Run.Pacer, cancellationToken)
            ?? throw new LeaseLostException();
        context.Saved(job, eTag, Now);
    }

    // After a batch or another step of progress: the checkpoint with a new lease, and the end of the slice.
    private async Task SaveProgressAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        await context.PaceAsync(cancellationToken);
        await SaveAsync(context, context.Checkpoint(leaseUntil: Now + DeletionTiming.Lease), cancellationToken);
        EnsureWithinSlice(context);
    }

    // Between steps without progress (an empty page, a page of accounts without a change): the checkpoint at least every
    // DeletionTiming.CheckpointInterval, so the lease holds through a long scan, and the end of the slice.
    private async Task KeepAliveAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        await context.PaceAsync(cancellationToken);

        if (Now - context.SavedAt >= DeletionTiming.CheckpointInterval)
        {
            await SaveAsync(context, context.Checkpoint(leaseUntil: Now + DeletionTiming.Lease), cancellationToken);
        }

        EnsureWithinSlice(context);
    }

    private void EnsureWithinSlice(PurgeContext context)
    {
        if (Now >= context.Run.Deadline)
        {
            throw new SliceEndedException();
        }
    }

    // Replaces a job guarded by its ETag in a batch of one operation; the new ETag, or null when the job changed or went.
    private async Task<string?> TryReplaceJobAsync(DeletionEntity job, string eTag, RequestUnitPacer? pacer, CancellationToken cancellationToken)
    {
        using var response = await Core.CreateTransactionalBatch(new PartitionKey(Partition))
            .ReplaceItem(job.Id, job, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag })
            .ExecuteAsync(cancellationToken);

        if (pacer is not null)
        {
            await pacer.SpendAsync(response.RequestCharge, CancellationToken.None);
        }

        if (response.IsSuccessStatusCode)
        {
            return response[0].ETag;
        }

        if (response.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return null;
        }

        response.ThrowIfFailed($"Saving the deletion {job.DeletionId}");
        return null;
    }

    private async Task<List<T>> QueryCoreAsync<T>(QueryDefinition query, RequestUnitPacer pacer, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        using var iterator = Core.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(Partition) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            await pacer.SpendAsync(response.Headers.RequestCharge, cancellationToken);
            var page = await JsonSerializer.DeserializeAsync<QueryPage<T>>(response.Content, _serializerOptions, cancellationToken);
            items.AddRange(page?.Documents ?? []);
        }

        return items;
    }

    private sealed record QueryPage<T>(List<T>? Documents);

    // One run of the worker: when its slice ends, and the pacer of its request units, shared by its jobs. A run whose job
    // another run took over (its save lost the ETag) stops: two runs at once would share no budget.
    private sealed class PurgeRun(DateTimeOffset deadline, RequestUnitPacer pacer)
    {
        public DateTimeOffset Deadline { get; } = deadline;

        public RequestUnitPacer Pacer { get; } = pacer;

        public bool IsTakenOver { get; set; }
    }

    // The run's slice ended: the job is saved for the next run.
    private sealed class SliceEndedException : Exception
    {
    }

    // A save lost the job's ETag: another run took the job over.
    private sealed class LeaseLostException : Exception
    {
    }

    // Cosmos DB kept throttling a batch.
    private sealed class PurgeThrottledException(string message) : Exception(message)
    {
    }
}
