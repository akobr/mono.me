using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Permission = _42.Platform.Storyteller.Accessing.Model.Permission;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The deletion tests: every test works in organizations of its own, through a deletion service of its own (over storage a
// test may intercept) with a clock it moves, and reads what was stored directly from core.
public abstract class DeletionTestsBase(Startup startup)
    : BaseTestsClass(startup)
{
    protected TestClock Clock { get; } = new(DateTimeOffset.UtcNow);

    protected IAccessService Access => Context.Services.GetRequiredService<IAccessService>();

    protected IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    protected JsonSerializerOptions SerializerOptions => Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>().Value;

    protected Container Core => Repositories.GetCore().Container;

    protected static string NewName(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..14];

    protected static string NewAccountId() => $"del-acc-{Guid.NewGuid():N}";

    protected CosmosDeletionService CreateService(
        IContainerRepositoryProvider storage = null,
        IDeletionProtection protection = null,
        DeletionOptions options = null,
        IMemoryCache cache = null)
    {
        return new CosmosDeletionService(
            storage ?? Repositories,
            Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
            Options.Create(options ?? new DeletionOptions()),
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            protection,
            Clock,
            AccessAuditRecords.Default);
    }

    // A new account that owns a new organization and its project "base"; returns the owner, the organization and the
    // project's key.
    protected async Task<(string OwnerId, string Organization, string ProjectKey)> CreateOrganizationAsync(string project = "base")
    {
        var ownerId = NewAccountId();
        var organization = NewName("do");
        await Access.CreateAccountAsync(
            new AccountCreate
            {
                IdentityId = ownerId,
                UserName = $"{ownerId}@example.com",
                Name = "Owner",
                Organization = organization,
                Project = project,
            },
            AccessCaller.System);
        return (ownerId, organization, $"{organization}.{project}");
    }

    protected async Task<string> CreateProjectAsync(string organization, string ownerId, string project = null)
    {
        var point = await Access.CreateAccessPointAsync(
            new AccessPointCreate
            {
                Organization = organization,
                Project = project ?? NewName("p"),
                OwnerId = ownerId,
            },
            AccessCaller.Account(ownerId));
        return point.Key;
    }

    // An account without memberships, created directly (CreateAccountAsync always creates an organization).
    protected async Task<string> CreateBareAccountAsync(Dictionary<string, AccountRole> accessMap = null)
    {
        var id = NewAccountId();
        await Core.CreateItemAsync(
            new AccountEntity { Id = id, UserName = $"{id}@example.com", Name = id, AccessMap = accessMap ?? new() },
            new PartitionKey(AccessPointEntity.Partition));
        return id;
    }

    protected Task<bool> GrantAsync(string actorId, string accountId, string pointKey, AccountRole role)
    {
        return Access.GrantPermissionAsync(
            new Permission { CreatedById = actorId, AccountId = accountId, AccessPointKey = pointKey, Role = role },
            AccessCaller.Account(actorId));
    }

    protected async Task<AccessPointEntity> ReadPointAsync(string key)
    {
        return await Core.TryReadItemAsync(
            $"{AccessPointEntity.IdPrefix}{key}",
            new PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<AccessPointEntity>(SerializerOptions));
    }

    protected async Task<DeletionEntity> ReadJobAsync(string deletionId)
    {
        return await Core.TryReadItemAsync(
            DeletionEntity.GetId(deletionId),
            new PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<DeletionEntity>(SerializerOptions));
    }

    // Writes a job as stored, for a state the worker would make (a claim, the end of a purge).
    protected async Task ReplaceJobAsync(DeletionEntity job)
    {
        await Core.ReplaceItemAsync(job, job.Id, new PartitionKey(AccessPointEntity.Partition));
    }

    protected async Task ReplacePointAsync(AccessPointEntity point)
    {
        await Core.ReplaceItemAsync(point, point.Id, new PartitionKey(AccessPointEntity.Partition));
    }

    protected async Task DeletePointAsync(string key)
    {
        await Core.DeleteItemAsync<AccessPointEntity>($"{AccessPointEntity.IdPrefix}{key}", new PartitionKey(AccessPointEntity.Partition));
    }

    // The access audit records of core for an access point, oldest first.
    protected async Task<IReadOnlyList<AccessAuditEntity>> ReadRecordsAsync(string accessPointKey)
    {
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Action) AND c.AccessPointKey = @key")
            .WithParameter("@prefix", AccessAuditEntity.IdPrefix)
            .WithParameter("@key", accessPointKey);
        var records = new List<AccessAuditEntity>();
        using var iterator = Core.GetItemQueryIterator<AccessAuditEntity>(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(AccessPointEntity.Partition) });

        while (iterator.HasMoreResults)
        {
            records.AddRange(await iterator.ReadNextAsync());
        }

        return records.OrderBy(record => record.Id, StringComparer.Ordinal).ToList();
    }

    protected sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(TimeSpan by) => Now += by;
    }

    // Protects the given access point keys, as the exhibition does.
    protected sealed class TestProtection(params string[] keys) : IDeletionProtection
    {
        public bool IsProtected(string accessPointKey, [NotNullWhen(true)] out string reason)
        {
            reason = keys.Contains(accessPointKey, StringComparer.Ordinal) ? "The exhibition uses this target." : null;
            return reason is not null;
        }

        public TimeSpan RetryDelay { get; init; } = DeletionTiming.ProtectedRetry;

        public TimeSpan GetRetryDelay(string accessPointKey) => RetryDelay;
    }
}
