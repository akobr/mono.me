#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The purge's tests: every test deletes targets of its own through a deletion service on a clock it moves, lets the
// window pass, and runs a worker of its own over the same storage (or storage a test intercepts). The worker's clock
// records every wait and lets it pass at once, so pacing and throttling cost no time. The suite's database is shared by
// the whole collection: before a run, the open jobs of earlier tests are set aside, so a run works on the test's jobs only.
public abstract class DeletionWorkerTestsBase(Startup startup)
    : DeletionTestsBase(startup)
{
    // The view that the seeded data has besides default.
    protected const string Staging = "staging";

    protected WorkerClock Time { get; } = new(DateTimeOffset.UtcNow);

    protected MemoryCache Cache { get; } = new(new MemoryCacheOptions());

    protected RecordingIdentityProvider IdentityProvider { get; } = new();

    protected RecordingEraser Eraser { get; } = new();

    protected RecordingArchives Archives { get; } = new();

    protected RecordingInvitationSender InvitationSender { get; } = new();

    protected IOptions<JsonSerializerOptions> JsonOptions => Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>();

    protected IViewService Views => Context.Services.GetRequiredService<IViewService>();

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected CosmosDeletionService CreateDeletions(IContainerRepositoryProvider? storage = null)
    {
        return new CosmosDeletionService(
            storage ?? Repositories,
            JsonOptions,
            Options.Create(new DeletionOptions()),
            Cache,
            null,
            Time,
            AccessAuditRecords.Default);
    }

    protected CosmosAccessService CreateAccess(IContainerRepositoryProvider? storage = null, IMachineAccessService? machines = null)
    {
        return new CosmosAccessService(storage ?? Repositories, JsonOptions, machines ?? new MachineRouter(IdentityProvider), AccessAuditRecords.Default);
    }

    protected DeletionWorker CreateWorker(
        IContainerRepositoryProvider? storage = null,
        IMachineAccessService? machines = null,
        IDeletionProtection? protection = null,
        KeyValueOptions? keyValueOptions = null,
        int budget = DeletionOptions.MaxMaxRequestUnitsPerSecond)
    {
        storage ??= Repositories;

        return new DeletionWorker(
            storage,
            JsonOptions,
            Options.Create(new DeletionOptions { MaxRequestUnitsPerSecond = budget }),
            Options.Create(keyValueOptions ?? new KeyValueOptions()),
            CreateAccess(storage, machines),
            Cache,
            [Eraser],
            protection,
            Time,
            AccessAuditRecords.Default,
            InvitationSender,
            Archives);
    }

    // Runs the worker on the test's jobs only: the open jobs of earlier tests are deleted first.
    protected async Task<int> RunAsync(DeletionWorker worker, IReadOnlyCollection<string> deletionIds, TimeSpan? slice = null, CancellationToken? cancellationToken = null)
    {
        await SetAsideOtherJobsAsync(deletionIds);
        return await worker.RunAsync(slice ?? DeletionTiming.Slice, cancellationToken ?? Cancellation);
    }

    // Whether a batch of the container organizations deletes data: deletes only, outside the partitions of access.
    protected static bool IsDataDelete(RecordedBatch batch)
    {
        return batch.Operations.Count > 0
            && batch.Operations.All(operation => operation.Kind == BatchOperationKind.Delete)
            && !IsAccessPartition(batch);
    }

    // Whether a batch is in a project's partition of access ("{project}.access" or "{project}.federation").
    protected static bool IsAccessPartition(RecordedBatch batch)
    {
        var key = batch.PartitionKey.ToString();
        return key.Contains(".access\"", StringComparison.Ordinal) || key.Contains(".federation\"", StringComparison.Ordinal);
    }

    // Lets the restore window of a deletion pass (the default 14 days).
    protected void PassTheWindow()
    {
        Time.Advance(TimeSpan.FromDays(15));
    }

    // A legacy project with a dot in its name (new names have none), such as "web.kv" next to "web".
    protected async Task CreateLegacyProjectAsync(string organization, string project, string ownerId)
    {
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = $"{organization}.{project}", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: Cancellation);
    }

    // A project's data in every partition kind, in the views default and staging (registered) and a view named "aca",
    // whose ids start like access audit records; with two machines (one of an API key, one of client credentials), a
    // machine certificate, a shared certificate, a federated issuer and an access audit record of the federation. Items
    // name their project as the stored ones do: all but those of meta, access and federation.
    protected async Task SeedProjectAsync(string organization, string project, string ownerId, IContainerRepositoryProvider? storage = null)
    {
        await Views.CreateViewAsync(organization, project, new ViewCreate { Name = Staging }, AuditActor.Account(ownerId));

        await SeedAsync(organization, $"{project}.rst.crm", "default.rst.crm", ("ViewName", "default"), ("AnnotationType", "Responsibility"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.rst.crm", "staging.rst.crm", ("ViewName", Staging), ("AnnotationType", "Responsibility"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.rst.crm", "aca.rst.crm", ("ViewName", "aca"), ("AnnotationType", "Responsibility"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.sbt.web", "default.sbt.web", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.template", "default.gen.rst", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.template", "staging.gen.rst", ("ViewName", Staging), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.schema", "default.cfs.t.rst", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.meta", "seed.staging.core", ("View", Staging), ("Set", "core"));
        await SeedAsync(organization, $"{project}.meta", "seed.default.core", ("View", "default"), ("Set", "core"));
        await SeedAsync(organization, $"{project}.kv.default", "kv.k1", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.kv.default", "kvv.k1.1", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.kv.staging", "kv.k1", ("ViewName", Staging), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.kv.staging", "kvv.k1.1", ("ViewName", Staging), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.audit", "kva.1", ("View", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.audit", "kva.2", ("View", Staging), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.audit", "kva.3", ("ProjectName", project));
        await SeedAsync(organization, $"{project}.usage", "kvu.2026-12-01", ("ProjectName", project));
        await SeedAsync(organization, $"{project}.transfer", "staging.exp.1", ("ViewName", Staging), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.transfer", "default.exp.2", ("ViewName", "default"), ("ProjectName", project));
        await SeedAsync(organization, $"{project}.access", "mcert.ABCDEF");
        await SeedAsync(organization, $"{project}.access", "scr.abcdef");
        await SeedAsync(organization, $"{project}.federation", "issuer-1", ("Issuer", "https://issuer.example"));
        await SeedAsync(
            organization,
            $"{project}.federation",
            $"aca.20261201000000000.{Guid.NewGuid():N}",
            ("AccessPointKey", $"{organization}.{project}"),
            ("Action", "IssuerCreated"));

        var access = CreateAccess(storage);
        await access.CreateMachineAccessAsync(
            new MachineAccessCreate { Organization = organization, Project = project, Scopes = [MachineScope.AnnotationRead], CredentialKind = MachineCredentialKind.ApiKey },
            AccessCaller.System);
        await access.CreateMachineAccessAsync(
            new MachineAccessCreate { Organization = organization, Project = project, Scopes = [MachineScope.AnnotationRead], CredentialKind = MachineCredentialKind.ClientCredentials },
            AccessCaller.System);
    }

    // The items a project purge removes from SeedProjectAsync's data, per partition kind; machines and credentials apart.
    protected static Dictionary<string, int> SeededProjectItems() => new(StringComparer.Ordinal)
    {
        ["rst"] = 3,
        ["sbt"] = 1,
        ["template"] = 2,
        ["schema"] = 1,
        ["meta"] = 3,
        ["kv"] = 4,
        ["audit"] = 3,
        ["transfer"] = 2,
        ["usage"] = 1,
    };

    protected async Task SeedAsync(string organization, string partitionKey, string id, params (string Name, object Value)[] properties)
    {
        var item = new JObject
        {
            ["id"] = id,
            ["Organization"] = organization,
            ["PartitionKey"] = partitionKey,
        };

        foreach (var (name, value) in properties)
        {
            item[name] = JToken.FromObject(value);
        }

        await Repositories.GetOrganizationContainer(organization).Container.UpsertItemAsync(
            item,
            OrganizationKeys.Key(organization, partitionKey),
            cancellationToken: Cancellation);
    }

    // Every item of an organization in the container organizations: its partition, its id, and whether it is an access
    // audit record (by its shape, as the purge tells them).
    protected async Task<List<StoredItem>> ListItemsAsync(string organization)
    {
        var repository = Repositories.GetOrganizationContainer(organization);
        var query = repository.WithOrganization(new QueryDefinition(
            $"SELECT c.id, c.PartitionKey, (STARTSWITH(c.id, 'aca.') AND IS_DEFINED(c.AccessPointKey) AND IS_DEFINED(c.Action)) AS IsAccessAudit FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter}"));
        var items = new List<StoredItem>();
        using var iterator = repository.Container.GetItemQueryIterator<JObject>(query, requestOptions: repository.QueryOptions());

        while (iterator.HasMoreResults)
        {
            foreach (var item in await iterator.ReadNextAsync(Cancellation))
            {
                items.Add(new StoredItem(item.Value<string>("PartitionKey")!, item.Value<string>("id")!, item.Value<bool>("IsAccessAudit")));
            }
        }

        return items;
    }

    protected async Task<AccountEntity?> ReadAccountAsync(string accountId)
    {
        return await Core.TryReadItemAsync(
            accountId,
            new PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<AccountEntity>(SerializerOptions),
            cancellationToken: Cancellation);
    }

    protected async Task<InvitationEntity> CreateInvitationAsync(string accessPointKey, string invitedById, InvitationStatus status = InvitationStatus.Pending, string? externalId = null)
    {
        var invitation = new InvitationEntity
        {
            InvitationId = Guid.NewGuid().ToString("N"),
            AccessPointKey = accessPointKey,
            Email = $"{Guid.NewGuid():N}@example.com",
            Role = AccountRole.Reader,
            Status = status,
            InvitedById = invitedById,
            CreatedAt = Time.Now,
            ExpiresAt = Time.Now.AddDays(30),
            ExternalInvitationId = externalId,
        };
        await Core.CreateItemAsync(invitation, new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
        return invitation;
    }

    // What an app of the account has in core for a project: a consent to write in it, and a request that waits. Returns
    // their ids.
    protected async Task<string[]> CreateWriteConsentAsync(string accessPointKey, string accountId)
    {
        var party = WriteConsentEntity.PartyOf(accountId, "mcp", "client_assistant", accessPointKey);
        var consent = WriteConsentEntity.Create(party, DeletionState.None, Time.Now.AddDays(7), Time.Now);
        var request = WriteConsentRequestEntity.Create(party, "482-915-037", Time.Now.AddMinutes(15), Time.Now);
        await Core.CreateItemAsync(consent, new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
        await Core.CreateItemAsync(request, new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
        return [consent.Id, request.Id];
    }

    protected async Task<bool> ExistsInCoreAsync(string id)
    {
        using var response = await Core.ReadItemStreamAsync(id, new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
        return response.IsSuccessStatusCode;
    }

    // Deletes every open job of core that is not one of the test's.
    private async Task SetAsideOtherJobsAsync(IReadOnlyCollection<string> deletionIds)
    {
        var query = new QueryDefinition(
                "SELECT VALUE c.DeletionId FROM c WHERE STARTSWITH(c.id, 'del.') AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status) AND c.Status IN ('Pending', 'Purging', 'Failed')");
        var open = new List<string>();
        using (var iterator = Core.GetItemQueryIterator<string>(query, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(AccessPointEntity.Partition) }))
        {
            while (iterator.HasMoreResults)
            {
                open.AddRange(await iterator.ReadNextAsync(Cancellation));
            }
        }

        foreach (var deletionId in open.Except(deletionIds, StringComparer.Ordinal))
        {
            using var response = await Core.DeleteItemStreamAsync(DeletionEntity.GetId(deletionId), new PartitionKey(AccessPointEntity.Partition), cancellationToken: Cancellation);
        }
    }

    protected sealed record StoredItem(string PartitionKey, string Id, bool IsAccessAudit);

    // The clock of the deletions and of the worker: it moves only when a test moves it, and every wait (the pacer, a
    // throttled batch) is recorded and passes at once.
    protected sealed class WorkerClock(DateTimeOffset now) : TimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> _waits = new();

        public DateTimeOffset Now { get; set; } = now;

        public IReadOnlyList<TimeSpan> Waits => _waits.ToArray();

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(TimeSpan by) => Now += by;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _waits.Enqueue(dueTime);

            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                ThreadPool.UnsafeQueueUserWorkItem(_ => callback(state), null);
            }

            return new PassedTimer();
        }

        private sealed class PassedTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    // Machines as the platform routes them: an API key needs nothing outside the document; client credentials live at the
    // identity provider, and without one a delete fails as PolicyAwareMachineAccessService fails it.
    protected sealed class MachineRouter(RecordingIdentityProvider? identityProvider) : IMachineAccessService
    {
        private int _deletes;

        public int Deletes => _deletes;

        public async Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model)
        {
            if (model.CredentialKind == MachineCredentialKind.ClientCredentials)
            {
                var created = await (identityProvider ?? throw NotConfigured()).CreateMachineAccessAsync(model);
                return created with { CredentialKind = MachineCredentialKind.ClientCredentials };
            }

            var id = Guid.NewGuid().ToString("D");
            return new MachineAccess
            {
                Id = id,
                ObjectId = id,
                AccessKey = "2s.raw-key",
                Scopes = model.Scopes ?? [],
                CredentialKind = MachineCredentialKind.ApiKey,
            };
        }

        public Task<string?> ResetMachineAccessAsync(string objectId, string organization, string project) => throw new NotSupportedException();

        public Task<bool> DeleteMachineAccessAsync(string objectId, string organization, string project) => throw new NotSupportedException();

        public async Task<bool> DeleteMachineAccessAsync(MachineAccess existingAccess, string organization, string project)
        {
            if (existingAccess.CredentialKind == MachineCredentialKind.ClientCredentials)
            {
                var deleted = await (identityProvider ?? throw NotConfigured()).DeleteMachineAccessAsync(existingAccess.ObjectId, organization, project);
                Interlocked.Increment(ref _deletes);
                return deleted;
            }

            Interlocked.Increment(ref _deletes);
            return true;
        }

        private static FeatureNotConfiguredException NotConfigured()
        {
            return new FeatureNotConfiguredException("Machine access with client credentials is not configured.", ErrorCodes.MachineAccessNotConfigured);
        }
    }

    // An identity provider of client credentials that records what it was asked.
    protected sealed class RecordingIdentityProvider : IIdentityProviderMachineAccessService
    {
        public ConcurrentQueue<string> Calls { get; } = new();

        // What happens while the provider creates a registration: it exists, and the caller has no answer yet.
        public Func<Task>? DuringCreate { get; set; }

        public async Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model)
        {
            var suffix = Guid.NewGuid().ToString("N");
            Calls.Enqueue($"create:conn_app_{suffix}");

            if (DuringCreate is { } duringCreate)
            {
                await duringCreate();
            }

            return new MachineAccess
            {
                Id = $"client_{suffix}",
                ObjectId = $"conn_app_{suffix}",
                AccessKey = $"secret-{suffix}",
                Scopes = model.Scopes ?? [],
            };
        }

        public Task<string?> ResetMachineAccessAsync(string objectId, string organization, string project) => throw new NotSupportedException();

        public Task<bool> DeleteMachineAccessAsync(string objectId, string organization, string project)
        {
            Calls.Enqueue($"delete:{objectId}");
            return Task.FromResult(true);
        }
    }

    // Records the scopes and policies a purge asked to delete the keys of, and answers that one key was deleted.
    protected sealed class RecordingEraser : IKeyEncryptionKeyEraser
    {
        public ConcurrentQueue<(KeyValueScope Scope, KeyValuePolicy? Policy)> Calls { get; } = new();

        // The refusal of the vault, until it is taken away.
        public Exception? Failure { get; set; }

        public Task<int> DeleteProjectKeysAsync(KeyValueScope scope, KeyValuePolicy? policy, CancellationToken cancellationToken = default)
        {
            Calls.Enqueue((scope, policy));
            return Failure is { } failure ? Task.FromException<int>(failure) : Task.FromResult(1);
        }
    }

    // Records the prefixes a purge deleted and answers two archives each.
    protected sealed class RecordingArchives : IViewArchiveStorage
    {
        public ConcurrentQueue<string> Prefixes { get; } = new();

        public Task UploadAsync(string name, Stream content, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(null);

        public Task DeleteAsync(string name, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<int> DeleteOlderThanAsync(DateTimeOffset threshold, CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> DeleteByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
        {
            ViewTransferNames.EnsureArchivePrefix(prefix);
            Prefixes.Enqueue(prefix);
            return Task.FromResult(2);
        }
    }

    protected sealed class RecordingInvitationSender : IInvitationSender
    {
        public ConcurrentQueue<string> Revoked { get; } = new();

        public Task<string?> SendAsync(Invitation invitation, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task RevokeAsync(string externalInvitationId, CancellationToken cancellationToken = default)
        {
            Revoked.Enqueue(externalInvitationId);
            return Task.CompletedTask;
        }
    }
}
