using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Entities.Annotations;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Deleting;

// The stages of a purge (DeletionStages): access first, then the data, the keys and the archives, then the invitations
// and the accounts, a sweep of late writes, and the access point last. An organization runs the stages of access and keys
// project by project, the next project's index in its cursor; every stage may repeat after a failure, since it removes
// what it still finds.
public sealed partial class DeletionWorker
{
    // An access audit record by its shape, not its id alone: the documents of a view named "aca" start with "aca." too.
    // The purge keeps every record, as the evidence of the deleted target, until AccessAudit:RetentionDays.
    private const string NotAccessAudit = "NOT (STARTSWITH(c.id, @auditPrefix) AND IS_DEFINED(c.AccessPointKey) AND IS_DEFINED(c.Action))";

    // What a machine delete costs about (two reads, the delete and its record in one batch): the access service reports no
    // charge, so the pacer waits this much after each.
    private const double MachineDeleteCharge = 20;

    private Task RunStageAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        return context.Stage switch
        {
            DeletionStage.Machines => ForEachProjectAsync(context, project => DeleteMachinesAsync(context, project, cancellationToken), cancellationToken),
            DeletionStage.Credentials => ForEachProjectAsync(context, project => DeleteCredentialsAsync(context, project, cancellationToken), cancellationToken),
            DeletionStage.Data or DeletionStage.Sweep => DeleteDataAsync(context, cancellationToken),
            DeletionStage.Keys => ForEachProjectAsync(context, project => DeleteKeysAsync(context, project, cancellationToken), cancellationToken),
            DeletionStage.Archives => DeleteArchivesAsync(context, cancellationToken),
            DeletionStage.Invitations => DeleteInvitationsAndConsentsAsync(context, cancellationToken),
            DeletionStage.Accounts => CleanAccountsAsync(context, cancellationToken),
            DeletionStage.Finalize => context.Job.Kind == DeletionTargetKind.View
                ? FinalizeViewAsync(context, cancellationToken)
                : FinalizeAccessPointAsync(context, cancellationToken),
            _ => Task.CompletedTask,
        };
    }

    // The project of a project's job, or every project of an organization's job from the cursor's index on.
    private async Task ForEachProjectAsync(PurgeContext context, Func<string, Task> action, CancellationToken cancellationToken)
    {
        if (context.Job.Kind != DeletionTargetKind.Organization)
        {
            await action(context.Project);
            return;
        }

        var projects = context.Job.Projects ?? [];

        for (var index = context.Cursor.Project; index < projects.Count; index++)
        {
            await action(ProjectOf(projects[index]));
            context.Cursor = PurgeCursor.Start with { Project = index + 1 };
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // Every machine of the project through the access service, as a System caller: its credential at the identity provider
    // first, then its document with a MachineDeleted record. A ClientCredentials machine whose provider is not configured
    // fails the job, so a registration is never left behind silently (decision 13). Before each delete the job saves the
    // machine's id, so a run that stops after the delete counts it once on resume, and never twice.
    private async Task DeleteMachinesAsync(PurgeContext context, string project, CancellationToken cancellationToken)
    {
        if (context.Cursor.Machine is { } started)
        {
            await _access.DeleteMachineAccessAsync(context.Organization, project, started, AccessCaller.System);
            context.Estimate(MachineDeleteCharge);
            context.Report = context.Report with { Machines = context.Report.Machines + 1 };
            context.Cursor = context.Cursor with { Machine = null };
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }

        var repository = _repositoryProvider.GetOrganizationContainer(context.Organization);
        var query = new QueryDefinition(
                $"SELECT TOP {MaxBatchOperations} VALUE c.id FROM c WHERE IS_DEFINED(c.ObjectId) AND IS_DEFINED(c.AccessKey) AND {NotAccessAudit}")
            .WithParameter("@auditPrefix", AccessAuditEntity.IdPrefix);

        while (true)
        {
            var machines = await QueryValuesAsync<string>(context, repository, query, repository.QueryOptions($"{project}.access"), cancellationToken);

            if (machines.Count == 0)
            {
                return;
            }

            foreach (var machine in machines)
            {
                context.Cursor = context.Cursor with { Machine = machine };
                await SaveProgressAsync(context, cancellationToken);

                var isDeleted = await _access.DeleteMachineAccessAsync(context.Organization, project, machine, AccessCaller.System);
                context.Estimate(MachineDeleteCharge);

                context.Report = context.Report with { Machines = context.Report.Machines + (isDeleted ? 1 : 0) };
                context.Cursor = context.Cursor with { Machine = null };
                context.Progressed();
            }

            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // What is left of the project's access without its machines: shared certificates, federated issuers and the retired
    // certificate records of older deployments (mcert.*), everything of {project}.access and {project}.federation but the
    // access audit records. None of them names a project; what does is a key/value pair of another one (the partition
    // "web.kv.federation" of a legacy project "web.kv" is also that of the view "federation" of "web").
    private async Task DeleteCredentialsAsync(PurgeContext context, string project, CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(context.Organization);
        var query = new QueryDefinition($"SELECT c.id, c.PartitionKey FROM c WHERE NOT IS_DEFINED(c.ProjectName) AND {NotAccessAudit}")
            .WithParameter("@auditPrefix", AccessAuditEntity.IdPrefix);

        foreach (var partition in new[] { $"{project}.access", $"{project}.federation" })
        {
            await DeleteFoundItemsAsync(
                context,
                repository,
                query,
                repository.QueryOptions(partition, PageSize),
                (_, count) => context.Report = context.Report with { Credentials = context.Report.Credentials + count },
                cancellationToken);
        }
    }

    // The data in the container organizations; the Sweep repeats it for what was written late (a usage flush, an audit
    // event). Organization-wide queries always filter on c.Organization; the access audit records stay.
    private async Task DeleteDataAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        var repository = _repositoryProvider.GetOrganizationContainer(job.Organization);

        switch (job.Kind)
        {
            case DeletionTargetKind.Organization:
            {
                var projects = (job.Projects ?? []).Select(ProjectOf).ToList();
                var query = repository.WithOrganization(new QueryDefinition(
                        $"SELECT c.id, c.PartitionKey FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} AND {NotAccessAudit}")
                    .WithParameter("@auditPrefix", AccessAuditEntity.IdPrefix));
                await DeleteFoundItemsAsync(
                    context,
                    repository,
                    query,
                    repository.QueryOptions(maxItemCount: PageSize),
                    (partitionKey, count) => context.AddItems(DeletionPartitions.KindOf(partitionKey, projects), count),
                    cancellationToken);
                break;
            }

            case DeletionTargetKind.Project:
            {
                var project = context.Project;
                var siblings = await ListDottedSiblingsAsync(context, cancellationToken);
                var query = repository.WithOrganization(DottedSiblings.Apply(
                    new QueryDefinition(
                        $"SELECT c.id, c.PartitionKey FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} "
                        + $"AND STARTSWITH(c.PartitionKey, @projectPrefix) AND {NotAccessAudit}{DottedSiblings.Conditions(siblings.Count)}"),
                    project,
                    siblings)
                    .WithParameter("@projectPrefix", $"{project}.")
                    .WithParameter("@auditPrefix", AccessAuditEntity.IdPrefix));
                await DeleteFoundItemsAsync(
                    context,
                    repository,
                    query,
                    repository.QueryOptions(maxItemCount: PageSize),
                    (partitionKey, count) => context.AddItems(DeletionPartitions.KindOf(partitionKey, project), count),
                    cancellationToken);
                break;
            }

            case DeletionTargetKind.View:
                await DeleteViewDataAsync(context, repository, cancellationToken);
                break;
        }
    }

    // A view's data (decision 12): its items in every partition of the project (by ViewName, never by an id prefix: a view
    // named "kv" or "aca" collides with type prefixes), the pairs of its key/value partition, its registration and seed
    // records, and its key/value audit events. The project's usage counters stay. Items of a sibling project whose name
    // starts with "{project}." are not the view's.
    private async Task DeleteViewDataAsync(PurgeContext context, OrganizationContainer repository, CancellationToken cancellationToken)
    {
        var project = context.Project;
        var view = context.Job.View ?? throw new InvalidOperationException($"The view deletion {context.Job.DeletionId} names no view.");
        void Count(string partitionKey, int count) => context.AddItems(DeletionPartitions.KindOf(partitionKey, project), count);

        var siblings = await ListDottedSiblingsAsync(context, cancellationToken);
        var shared = repository.WithOrganization(DottedSiblings.Apply(
            new QueryDefinition(
                $"SELECT c.id, c.PartitionKey FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} "
                + $"AND STARTSWITH(c.PartitionKey, @projectPrefix) AND c.ViewName = @view AND {NotAccessAudit}{DottedSiblings.Conditions(siblings.Count)}"),
            project,
            siblings)
            .WithParameter("@projectPrefix", $"{project}.")
            .WithParameter("@view", view)
            .WithParameter("@auditPrefix", AccessAuditEntity.IdPrefix));
        await DeleteFoundItemsAsync(context, repository, shared, repository.QueryOptions(maxItemCount: PageSize), Count, cancellationToken);

        // Every pair names its project: the partition "web.kv.meta" of the view "meta" is also that of the registrations of a
        // legacy project "web.kv".
        var pairs = new QueryDefinition("SELECT c.id, c.PartitionKey FROM c WHERE c.ProjectName = @project")
            .WithParameter("@project", project);
        await DeleteFoundItemsAsync(
            context,
            repository,
            pairs,
            repository.QueryOptions(PartitionKeys.GetKeyValues(project, view), PageSize),
            Count,
            cancellationToken);

        // The registration "view.{view}" and the seed records of the view's data sets, by their View (a legacy view name may
        // hold dots, so not by the id "seed.{view}.{set}").
        var meta = new QueryDefinition(
                "SELECT c.id, c.PartitionKey FROM c WHERE c.id = @registration OR (STARTSWITH(c.id, @seedPrefix) AND IS_DEFINED(c[\"Set\"]) AND c.View = @view)")
            .WithParameter("@registration", $"{ViewEntity.IdPrefix}{view}")
            .WithParameter("@seedPrefix", "seed.")
            .WithParameter("@view", view);
        await DeleteFoundItemsAsync(context, repository, meta, repository.QueryOptions(ViewEntity.GetPartitionKey(project), PageSize), Count, cancellationToken);

        var audit = new QueryDefinition("SELECT c.id, c.PartitionKey FROM c WHERE c.View = @view")
            .WithParameter("@view", view);
        await DeleteFoundItemsAsync(
            context,
            repository,
            audit,
            repository.QueryOptions(CosmosKeyValueAuditLog.GetPartitionKey(project), PageSize),
            Count,
            cancellationToken);
    }

    // The key-encryption keys of a project at every level with an eraser, by the policy and the instance its point still
    // holds; a customer's key (Byok) is never deleted, its policy goes with the point.
    private async Task DeleteKeysAsync(PurgeContext context, string project, CancellationToken cancellationToken)
    {
        if (_erasers.Count == 0)
        {
            return;
        }

        var point = await DeletedAccessPoints.ReadAsync(Core, $"{context.Organization}.{project}", _serializerOptions, cancellationToken);
        var scope = new KeyValueScope(context.Organization, project, point?.Instance);
        var policy = point is null || point.IsStub() ? null : point.KeyValues;
        var deleted = 0;

        foreach (var eraser in _erasers)
        {
            deleted += await eraser.DeleteProjectKeysAsync(scope, policy, cancellationToken);
        }

        context.Report = context.Report with { Keys = context.Report.Keys + deleted };
        context.Progressed();

        if (deleted > 0)
        {
            _logger.LogInformation("The purge {DeletionId} deleted {Keys} key-encryption keys of a project.", context.Job.DeletionId, deleted);
        }
    }

    // The export and import archives under the target's folder: "{organization}/", "{organization}/{project}/" or
    // "{organization}/{project}/{view}/".
    private async Task DeleteArchivesAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        if (_archives is null)
        {
            _logger.LogDebug("No archive storage: the purge {DeletionId} has no archives to delete.", context.Job.DeletionId);
            return;
        }

        var job = context.Job;
        var prefix = job.Kind switch
        {
            DeletionTargetKind.Organization => ViewTransferNames.GetArchivePrefix(job.Organization),
            DeletionTargetKind.Project => ViewTransferNames.GetArchivePrefix(job.Organization, context.Project),
            _ => ViewTransferNames.GetArchivePrefix(job.Organization, context.Project, job.View),
        };
        var deleted = await _archives.DeleteByPrefixAsync(prefix, cancellationToken);

        context.Report = context.Report with { Archives = context.Report.Archives + deleted };
        context.Progressed();
    }

    private async Task DeleteInvitationsAndConsentsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        await DeleteInvitationsAsync(context, cancellationToken);
        await DeleteWriteConsentsAsync(context, cancellationToken);
    }

    // The invitations to the target (for an organization also to its projects): a pending one sent through the identity
    // provider is revoked there first, best effort, so its email no longer works.
    private async Task DeleteInvitationsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        var query = new QueryDefinition(
                $"SELECT TOP {MaxBatchOperations} c.id, c.Status, c.ExternalInvitationId FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.AccessPointKey) AND "
                + (job.Kind == DeletionTargetKind.Organization ? "(c.AccessPointKey = @key OR STARTSWITH(c.AccessPointKey, @keyPrefix))" : "c.AccessPointKey = @key"))
            .WithParameter("@prefix", InvitationEntity.IdPrefix)
            .WithParameter("@key", job.Key)
            .WithParameter("@keyPrefix", $"{job.Key}.");

        while (true)
        {
            var invitations = await QueryCoreAsync<InvitationRow>(query, context.Run.Pacer, cancellationToken);

            if (invitations.Count == 0)
            {
                return;
            }

            foreach (var invitation in invitations)
            {
                if (invitation.Status == nameof(InvitationStatus.Pending) && !string.IsNullOrWhiteSpace(invitation.ExternalInvitationId))
                {
                    await TryRevokeAsync(invitation.ExternalInvitationId, cancellationToken);
                }
            }

            await DeleteBatchAsync(
                context,
                Core,
                new PartitionKey(Partition),
                invitations.Select(invitation => invitation.Id).ToList(),
                deleted => context.Report = context.Report with { Invitations = context.Report.Invitations + deleted.Count },
                cancellationToken);
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // What persons let client apps write in the target (for an organization also in its projects), and the requests that
    // wait. They could not be used in a later project of the name (its instance differs), but would stay in the lists of
    // the persons until they end. Not counted in the report.
    private async Task DeleteWriteConsentsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        var query = new QueryDefinition(
                $"SELECT TOP {MaxBatchOperations} VALUE c.id FROM c WHERE (STARTSWITH(c.id, @consents) OR STARTSWITH(c.id, @requests)) AND IS_DEFINED(c.AccessPointKey) AND "
                + (job.Kind == DeletionTargetKind.Organization ? "(c.AccessPointKey = @key OR STARTSWITH(c.AccessPointKey, @keyPrefix))" : "c.AccessPointKey = @key"))
            .WithParameter("@consents", WriteConsentEntity.IdPrefix)
            .WithParameter("@requests", WriteConsentRequestEntity.IdPrefix)
            .WithParameter("@key", job.Key)
            .WithParameter("@keyPrefix", $"{job.Key}.");

        while (true)
        {
            var ids = await QueryCoreAsync<string>(query, context.Run.Pacer, cancellationToken);

            if (ids.Count == 0)
            {
                return;
            }

            await DeleteBatchAsync(context, Core, new PartitionKey(Partition), ids, _ => { }, cancellationToken);
            context.Progressed();
            await SaveProgressAsync(context, cancellationToken);
        }
    }

    // Every account that holds the target's key (for an organization also its projects' keys) loses it. The accounts are
    // scanned rather than taken from the points' maps: a stale entry would otherwise give its old role on a target created
    // later under the same name. The scan's continuation is the cursor.
    private async Task CleanAccountsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        var job = context.Job;
        Func<string, bool> isRemoved = job.Kind == DeletionTargetKind.Organization
            ? key => string.Equals(key, job.Organization, StringComparison.Ordinal) || key.StartsWith($"{job.Organization}.", StringComparison.Ordinal)
            : key => string.Equals(key, job.Key, StringComparison.Ordinal);
        var query = new QueryDefinition("SELECT c.id, c.AccessMap FROM c WHERE IS_DEFINED(c.UserName) AND IS_DEFINED(c.AccessMap)");
        var continuation = context.Cursor.Continuation;

        while (true)
        {
            using var iterator = Core.GetItemQueryStreamIterator(
                query,
                continuation,
                new QueryRequestOptions { PartitionKey = new PartitionKey(Partition), MaxItemCount = PageSize });

            if (!iterator.HasMoreResults)
            {
                return;
            }

            using var response = await iterator.ReadNextAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.BadRequest && continuation is not null)
            {
                // A continuation the service no longer takes: the scan starts again, which only re-reads accounts.
                continuation = null;
                context.Cursor = context.Cursor with { Continuation = null };
                continue;
            }

            response.EnsureSuccessStatusCode();
            context.Charge(response.Headers.RequestCharge);
            var page = await System.Text.Json.JsonSerializer.DeserializeAsync<QueryPage<AccountRow>>(response.Content, _serializerOptions, cancellationToken);
            var changed = 0;

            foreach (var account in page?.Documents ?? [])
            {
                if (account.AccessMap is null || !account.AccessMap.Keys.Any(isRemoved))
                {
                    continue;
                }

                if (await RemoveKeysAsync(context, account.Id, isRemoved, cancellationToken))
                {
                    context.Report = context.Report with { Accounts = context.Report.Accounts + 1 };
                    context.Progressed();
                    changed++;
                }

                // Each change is a batch of its own: the pacer waits for it before the next one (spec section 7), not once
                // per page of up to PageSize accounts, so a page of many members never bursts over the budget, and the lease
                // holds through it. The cursor is still at the start of the page: a run that resumes there finds the
                // accounts that lost the key already and passes them over.
                await KeepAliveAsync(context, cancellationToken);
            }

            continuation = response.ContinuationToken;
            context.Cursor = context.Cursor with { Continuation = continuation };

            if (changed > 0)
            {
                await SaveProgressAsync(context, cancellationToken);
            }
            else
            {
                await KeepAliveAsync(context, cancellationToken);
            }

            if (continuation is null)
            {
                return;
            }
        }
    }

    // Removes the keys from one account, guarded by its ETag; read again on a concurrent change.
    private async Task<bool> RemoveKeysAsync(PurgeContext context, string accountId, Func<string, bool> isRemoved, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (account, eTag) = await Core.TryReadItemWithETagAsync(
                accountId,
                new PartitionKey(Partition),
                stream => stream.DeserializeSystemTextJson<AccountEntity>(_serializerOptions),
                cancellationToken: cancellationToken);

            if (account is null || eTag is null)
            {
                return false;
            }

            var removed = account.AccessMap.Keys.Where(isRemoved).ToList();

            if (removed.Count == 0)
            {
                return false;
            }

            var map = new Dictionary<string, AccountRole>(account.AccessMap, StringComparer.Ordinal);

            foreach (var key in removed)
            {
                map.Remove(key);
            }

            using var response = await Core.CreateTransactionalBatch(new PartitionKey(Partition))
                .ReplaceItem(account.Id, account with { AccessMap = map }, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag })
                .ExecuteAsync(cancellationToken);
            context.Charge(response.RequestCharge);

            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }

            if (response.StatusCode == HttpStatusCode.PreconditionFailed && attempt < MaxAttempts)
            {
                continue;
            }

            response.ThrowIfFailed($"Removing a deleted target from the account {accountId}");
        }
    }

    private async Task TryRevokeAsync(string externalInvitationId, CancellationToken cancellationToken)
    {
        if (_invitationSender is null)
        {
            return;
        }

        try
        {
            await _invitationSender.RevokeAsync(externalInvitationId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Revoking the external invitation {ExternalInvitationId} failed; the invitation is deleted anyway.", externalInvitationId);
        }
    }

    // Projects of the organization whose names start with "{project}." (legacy dotted names): their partitions start with
    // the project's prefix too, so the project's queries skip them.
    private Task<List<string>> ListDottedSiblingsAsync(PurgeContext context, CancellationToken cancellationToken)
    {
        return DottedSiblings.ListAsync(Core, context.Organization, context.Project, _serializerOptions, context.Run.Pacer, cancellationToken);
    }

    private sealed record InvitationRow(string Id, string? Status, string? ExternalInvitationId);

    private sealed record AccountRow(string Id, Dictionary<string, System.Text.Json.JsonElement>? AccessMap);
}
