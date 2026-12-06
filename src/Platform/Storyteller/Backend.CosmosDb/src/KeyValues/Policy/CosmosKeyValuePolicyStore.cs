using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.KeyValues;

// The policy lives on the project's access point (core container, partition "access"), next to the machine
// authentication policy. Reads are cached for a minute, together with the scope of the project's keys (its instance);
// writes are conditional on the policy version.
public class CosmosKeyValuePolicyStore : IKeyValuePolicyStore
{
    private const string Partition = "access";

    // How often a save is tried when the access point changed meanwhile without a change of the policy's version.
    private const int MaxAttempts = 3;
    private static readonly TimeSpan CacheExpiration = TimeSpan.FromSeconds(60);

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly IMemoryCache _cache;
    private readonly AccessAuditRecords _audit;

    public CosmosKeyValuePolicyStore(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        IMemoryCache cache,
        AccessAuditRecords? audit = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _cache = cache;
        _audit = audit ?? AccessAuditRecords.Default;
    }

    public async Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return (await GetCachedAsync(organization, project, cancellationToken)).Policy;
    }

    public async Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return (await ReadIntoCacheAsync(organization, project, cancellationToken)).Policy;
    }

    public async Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return (await GetCachedAsync(organization, project, cancellationToken)).Scope;
    }

    public async Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(caller);

        // Only in an answer (KeyValuePolicy.SecretDeliveryOptions): whoever saves a policy they were answered, the options,
        // which follow from other settings, are neither stored nor cached.
        policy = policy with { SecretDeliveryOptions = null };

        var repository = _repositoryProvider.GetCore();

        // A write of another part of the access point (a membership, the settings, a deletion) moves its ETag but not the
        // policy's version: the point is read again and the policy tried once more, and refused when the point is deleted
        // now. Only a change of the version itself answers PolicyVersionMismatch.
        for (var attempt = 1; ; attempt++)
        {
            var (entity, etag) = await ReadAsync(organization, project, cancellationToken);

            if (entity is null)
            {
                throw new NotFoundException($"The project '{organization}.{project}' does not exist.");
            }

            // The caller's role was decided before the call; a deleted project or organization is refused.
            await DeletedAccessPoints.EnsureActiveAsync(repository.Container, entity, _serializerOptions, cancellationToken);

            var storedVersion = entity.KeyValues?.Version ?? 0;

            if (policy.Version != storedVersion + 1)
            {
                _cache.Remove(GetCacheKey(organization, project));
                throw new ConflictException(
                    $"The key/value policy of '{organization}.{project}' is at version {storedVersion}; reload and retry.",
                    ErrorCodes.PolicyVersionMismatch);
            }

            var batch = repository.Container.CreateTransactionalBatch(new PartitionKey(Partition))
                .ReplaceItem(entity.Id, entity with { KeyValues = policy }, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag });

            // Only what decides who gets secrets and how is recorded: key versions, health and rewrap progress change no view.
            var oldView = AccessAuditValues.KeyValuePolicy(entity.KeyValues ?? KeyValuePolicyDefaults.Create());
            var newView = AccessAuditValues.KeyValuePolicy(policy);

            if (!string.Equals(oldView, newView, StringComparison.Ordinal))
            {
                batch.CreateItem(_audit.ForAccessPoint($"{organization}.{project}", new AccessAuditChange(AccessAuditAction.KeyValuePolicyChanged, caller)
                {
                    OldValue = oldView,
                    NewValue = newView,
                }));
            }

            using var response = await batch.ExecuteAsync(cancellationToken);

            if (response.Failed(HttpStatusCode.PreconditionFailed))
            {
                _cache.Remove(GetCacheKey(organization, project));

                if (attempt < MaxAttempts)
                {
                    // the next read tells a change of the version (a mismatch) from a write of another part of the point
                    continue;
                }

                throw new ConflictException(
                    $"The access point '{organization}.{project}' was changed concurrently; reload and retry.",
                    ErrorCodes.PolicyVersionMismatch);
            }

            response.ThrowIfFailed($"Saving the key/value policy of '{organization}.{project}'");

            _cache.Set(GetCacheKey(organization, project), new CachedPolicy(policy, ScopeOf(organization, project, entity)), CacheExpiration);
            return policy;
        }
    }

    public async Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default)
    {
        // The projects with a policy and, in the same query, the organizations with a deletion stamp: a deleted project
        // and every project of a deleted organization are left out, so the maintenance never touches them.
        var repository = _repositoryProvider.GetCore();
        var query = new QueryDefinition(
                "SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND (IS_DEFINED(c.KeyValues) OR (NOT CONTAINS(c.Key, @separator) AND IS_DEFINED(c.Deletion)))")
            .WithParameter("@prefix", AccessPointEntity.IdPrefix)
            .WithParameter("@separator", ".");
        var projects = new List<AccessPointEntity>();
        var deletedOrganizations = new HashSet<string>(StringComparer.Ordinal);

        using var iterator = repository.Container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(Partition) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = await JsonSerializer.DeserializeAsync<QueryPage<AccessPointEntity>>(response.Content, _serializerOptions, cancellationToken);

            foreach (var entity in page?.Documents ?? [])
            {
                if (!entity.Key.Contains('.'))
                {
                    if (entity.Deletion is not null)
                    {
                        deletedOrganizations.Add(entity.Key);
                    }
                }
                else if (entity.KeyValues is not null && entity.Deletion is null)
                {
                    projects.Add(entity);
                }
            }
        }

        var result = new List<(string, string, KeyValuePolicy, KeyValueScope)>();

        foreach (var entity in projects)
        {
            var segments = entity.Key.Split('.', 2);

            if (!deletedOrganizations.Contains(segments[0]))
            {
                result.Add((segments[0], segments[1], entity.KeyValues!, ScopeOf(segments[0], segments[1], entity)));
            }
        }

        return result;
    }

    private static string GetCacheKey(string organization, string project)
    {
        return $"kvpolicy:{organization}.{project}";
    }

    private static KeyValueScope ScopeOf(string organization, string project, AccessPointEntity? entity)
    {
        return new KeyValueScope(organization, project, entity?.Instance);
    }

    private async Task<CachedPolicy> GetCachedAsync(string organization, string project, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(GetCacheKey(organization, project), out CachedPolicy? cached) && cached is not null)
        {
            return cached;
        }

        return await ReadIntoCacheAsync(organization, project, cancellationToken);
    }

    private async Task<CachedPolicy> ReadIntoCacheAsync(string organization, string project, CancellationToken cancellationToken)
    {
        var (entity, _) = await ReadAsync(organization, project, cancellationToken);
        var cached = new CachedPolicy(entity?.KeyValues ?? KeyValuePolicyDefaults.Create(), ScopeOf(organization, project, entity));

        // a slow read can put back a copy older than a concurrent save's; the cache expires within a minute, and every
        // change reads past it, so a stale copy never rejects a current version for longer
        _cache.Set(GetCacheKey(organization, project), cached, CacheExpiration);
        return cached;
    }

    private async Task<(AccessPointEntity? Entity, string? ETag)> ReadAsync(string organization, string project, CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetCore();
        return await repository.Container.TryReadItemWithETagAsync(
            $"apt.{organization}.{project}",
            new PartitionKey(Partition),
            stream => stream.DeserializeSystemTextJson<AccessPointEntity>(_serializerOptions),
            cancellationToken: cancellationToken);
    }

    private sealed record QueryPage<T>(List<T>? Documents);

    // The policy and the scope of the project's keys, from one read of its access point.
    private sealed record CachedPolicy(KeyValuePolicy Policy, KeyValueScope Scope);
}
