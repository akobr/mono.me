using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues.Audit;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.KeyValues;

// Re-wraps move the data keys of stored envelopes to the current key version after a rotation; the ciphertext
// itself does not change. The daily checks notice new key versions and the health of the customer's key. Neither touches a
// level that the deployment turned off: its keys are left alone, and a pending re-wrap of it waits.
public class CosmosKeyValueMaintenanceService : IKeyValueMaintenanceService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(20);

    private readonly IKeyValuePolicyStore _policies;
    private readonly IReadOnlyDictionary<KeyValueProtection, IKeyEncryptionProvider> _providers;
    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly IDeploymentAvailability _availability;
    private readonly IKeyValueAuditLog? _audit;
    private readonly KeyValueOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CosmosKeyValueMaintenanceService> _logger;
    private readonly IDeletionStateReader _deletionState;

    public CosmosKeyValueMaintenanceService(
        IKeyValuePolicyStore policies,
        IEnumerable<IKeyEncryptionProvider> providers,
        IContainerRepositoryProvider repositoryProvider,
        IOptions<KeyValueOptions> options,
        IDeploymentAvailability availability,
        IKeyValueAuditLog? audit = null,
        TimeProvider? timeProvider = null,
        ILogger<CosmosKeyValueMaintenanceService>? logger = null,
        IDeletionStateReader? deletionState = null)
    {
        _policies = policies;
        _providers = providers.ToDictionary(provider => provider.Protection);
        _repositoryProvider = repositoryProvider;
        _audit = audit;
        _options = options.Value;
        _availability = availability;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<CosmosKeyValueMaintenanceService>.Instance;
        _deletionState = deletionState ?? DeletionStateReader.None;
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        // the list leaves out deleted projects and the projects of deleted organizations; a project deleted during the run
        // is refused by the checks before every key and every write below, and skipped
        foreach (var (organization, project, _, _) in await _policies.ListAsync(cancellationToken))
        {
            try
            {
                var policy = await CheckKeysAsync(organization, project, force: false, cancellationToken);

                if (policy.Rewrap is { CompletedAt: null } pending)
                {
                    await RewrapAsync(organization, project, pending.Protection, cancellationToken);
                }
            }
            catch (TargetDeletedException)
            {
                _logger.LogInformation("The key/value maintenance skipped {Organization}.{Project}: it was deleted during the run", organization, project);
            }
            catch (NotFoundException)
            {
                _logger.LogInformation("The key/value maintenance skipped {Organization}.{Project}: it was purged during the run", organization, project);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "The key/value maintenance of {Organization}.{Project} failed", organization, project);
            }
        }
    }

    public async Task<KeyValuePolicy> CheckKeysAsync(string organization, string project, bool force = false, CancellationToken cancellationToken = default)
    {
        var policy = await _policies.GetAsync(organization, project, cancellationToken);
        var now = _timeProvider.GetUtcNow();
        var lastCheck = new[] { policy.Standard?.CheckedAt, policy.Hsm?.Key?.CheckedAt, policy.Byok?.LastCheckedAt }.Max();

        // a Standard key the policy does not know yet is recorded at once, whenever the other keys were checked (424-167)
        var standardMissing = policy.Standard is null
            && policy.AllowedProtections.Contains(KeyValueProtection.Standard)
            && _providers.ContainsKey(KeyValueProtection.Standard);

        if (!force && !standardMissing && lastCheck is not null && now - lastCheck.Value < CheckInterval)
        {
            return policy;
        }

        // from the same cached read of the access point as the policy: the keys of the project's instance
        var scope = await _policies.GetScopeAsync(organization, project, cancellationToken);
        var updated = policy;

        foreach (var level in new[] { KeyValueProtection.Standard, KeyValueProtection.Hsm })
        {
            var known = level == KeyValueProtection.Standard ? updated.Standard : updated.Hsm?.Key;

            if (!updated.AllowedProtections.Contains(level)
                || !_providers.TryGetValue(level, out var provider)
                || !await IsOfferedAsync(level, cancellationToken))
            {
                continue;
            }

            // the Standard key is free and is made sure of; an HSM key costs money and is only checked once it exists
            if (known is null && level == KeyValueProtection.Hsm)
            {
                continue;
            }

            if (known is null)
            {
                // no key is created for a deleted target
                await EnsureActiveAsync(organization, project, cancellationToken);
            }

            var info = known is null
                ? await provider.EnsureKeyAsync(scope, updated, cancellationToken)
                : await provider.GetKeyInfoAsync(scope, updated, cancellationToken);
            var isNewVersion = known is not null && !string.Equals(info.CurrentKeyVersion, known.CurrentKeyVersion, StringComparison.Ordinal);

            if (isNewVersion && IsRewrappingAnother(updated, level))
            {
                info = known!;
                isNewVersion = false;
            }

            updated = CosmosKeyValuePolicyService.WithKeyInfo(updated, level, info with { CheckedAt = now });

            if (isNewVersion && updated.Rewrap is null or { CompletedAt: not null })
            {
                updated = updated with { Rewrap = new RewrapStatus { Protection = level, TargetKeyVersion = info.CurrentKeyVersion, StartedAt = now, Remaining = -1 } };
            }
        }

        if (updated.Byok is { } byok
            && _providers.TryGetValue(KeyValueProtection.Byok, out var customer)
            && await IsOfferedAsync(KeyValueProtection.Byok, cancellationToken))
        {
            try
            {
                var info = await customer.GetKeyInfoAsync(scope, updated, cancellationToken);
                var versionChanged = byok.CurrentKeyVersion is not null && !string.Equals(info.CurrentKeyVersion, byok.CurrentKeyVersion, StringComparison.Ordinal);

                if (versionChanged && IsRewrappingAnother(updated, KeyValueProtection.Byok))
                {
                    info = info with { CurrentKeyVersion = byok.CurrentKeyVersion! };
                    versionChanged = false;
                }

                updated = updated with
                {
                    Byok = byok with { Health = CustomerKeyHealth.Healthy, CurrentKeyVersion = info.CurrentKeyVersion, LastCheckedAt = now, LastError = null },
                };

                if (versionChanged && updated.Rewrap is null or { CompletedAt: not null })
                {
                    updated = updated with { Rewrap = new RewrapStatus { Protection = KeyValueProtection.Byok, TargetKeyVersion = info.CurrentKeyVersion, StartedAt = now, Remaining = -1 } };
                }
            }
            catch (StorytellerException exception)
            {
                updated = updated with { Byok = byok with { Health = CustomerKeyHealth.Unavailable, LastCheckedAt = now, LastError = exception.Message } };

                if (byok.Health != CustomerKeyHealth.Unavailable)
                {
                    await AuditAsync(organization, project, KeyValueAuditOperation.ByokUnavailable, exception.Message, cancellationToken);
                }
            }
        }

        if (updated == policy)
        {
            return policy;
        }

        return await SaveAsync(organization, project, updated, cancellationToken);
    }

    public async Task<KeyValuePolicy> RecordStandardKeyAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        if (!_providers.TryGetValue(KeyValueProtection.Standard, out var provider))
        {
            return await _policies.GetAsync(organization, project, cancellationToken);
        }

        for (var attempt = 0; ; attempt++)
        {
            // past the cache: the caller's copy had no key, and another instance may have recorded it meanwhile
            var policy = await _policies.GetCurrentAsync(organization, project, cancellationToken);

            if (policy.Standard is not null)
            {
                return policy;
            }

            // the read above refreshed the cached scope with the policy
            var scope = await _policies.GetScopeAsync(organization, project, cancellationToken);

            // read fresh: the write has just wrapped with the key, and the provider's ensured info is stale after a rotation
            var info = await provider.GetKeyInfoAsync(scope, policy, cancellationToken);
            var now = _timeProvider.GetUtcNow();
            var recorded = CosmosKeyValuePolicyService.WithKeyInfo(policy, KeyValueProtection.Standard, info with { CheckedAt = now }) with
            {
                Version = policy.Version + 1,
                Modified = AuditStamp.Of(AuditActor.System, now),
            };

            try
            {
                // nothing is recorded into a deleted target
                await EnsureActiveAsync(organization, project, cancellationToken);
                return await _policies.SetAsync(organization, project, recorded, AccessCaller.System, cancellationToken);
            }
            catch (ConflictException exception) when (exception.ErrorCode == ErrorCodes.PolicyVersionMismatch && attempt < 2)
            {
                // another first write or an Administrator was faster; the next attempt reads their policy and stops when
                // it already knows the key
            }
            catch (NotFoundException)
            {
                // a project without an access point has no policy to record into
                return policy;
            }
            catch (TargetDeletedException)
            {
                // a deleted project keeps its policy as it is; its purge removes the key
                return policy;
            }
        }
    }

    public async Task<RewrapStatus?> RewrapAsync(string organization, string project, KeyValueProtection protection, CancellationToken cancellationToken = default)
    {
        if (!_providers.TryGetValue(protection, out var provider) || !await IsOfferedAsync(protection, cancellationToken))
        {
            return null;
        }

        // past the cache: the end of the run compares the stored re-wrap with this one
        var policy = await _policies.GetCurrentAsync(organization, project, cancellationToken);
        var scope = await _policies.GetScopeAsync(organization, project, cancellationToken);
        var info = await provider.GetKeyInfoAsync(scope, policy, cancellationToken);
        var now = _timeProvider.GetUtcNow();
        var status = policy.Rewrap is { CompletedAt: null } pending && pending.Protection == protection
            ? pending with { TargetKeyVersion = info.CurrentKeyVersion }
            : new RewrapStatus { Protection = protection, TargetKeyVersion = info.CurrentKeyVersion, StartedAt = now, Remaining = -1 };

        // every key/value partition of the project: an organization-wide query, isolated by its predicate on c.Organization
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var query = repository.WithOrganization(new QueryDefinition(
                "SELECT c.id, c.PartitionKey, c._etag, c.ttl, c._ts, c.Content FROM c "
                + "WHERE c.Organization = @organization AND STARTSWITH(c.PartitionKey, @prefix) AND c.Content.Protection = @level "
                + "AND IS_DEFINED(c.Content.Encrypted) AND NOT ENDSWITH(c.Content.Encrypted.KeyId, @versionSuffix)")
            .WithParameter("@prefix", $"{project}.{PartitionKeys.KeyValuesPartitionInfix}.")
            .WithParameter("@level", protection.ToString())
            .WithParameter("@versionSuffix", $"/{info.CurrentKeyVersion}"));

        long processed = 0;
        string? lastError = null;
        using var throttler = new SemaphoreSlim(Math.Max(1, _options.Protection.MaxConcurrentKeyOperations));
        using var iterator = repository.Container.GetItemQueryIterator<RewrapRow>(query, requestOptions: repository.QueryOptions(maxItemCount: 100));

        while (iterator.HasMoreResults)
        {
            // no envelope of a deleted target is written, also by a run that started before the delete
            await EnsureActiveAsync(organization, project, cancellationToken);
            var page = await iterator.ReadNextAsync(cancellationToken);

            await Task.WhenAll(page.Select(async row =>
            {
                await throttler.WaitAsync(cancellationToken);

                try
                {
                    if (await RewrapOneAsync(repository, provider, scope, policy, row, cancellationToken))
                    {
                        Interlocked.Increment(ref processed);
                    }
                }
                catch (Exception exception) when (exception is StorytellerException or KeyValueIntegrityException or CosmosException)
                {
                    lastError = exception.Message;
                    _logger.LogWarning(exception, "Could not re-wrap {Id} of {Project}", row.Id, project);
                }
                finally
                {
                    throttler.Release();
                }
            }));
        }

        status = status with
        {
            Processed = status.Processed + processed,
            Remaining = lastError is null ? 0 : -1,
            CompletedAt = lastError is null ? _timeProvider.GetUtcNow() : null,
            LastError = lastError,
        };

        // a rotation during this run started a re-wrap of its own: keep it pending for the next run. A pending re-wrap
        // that was already there, with a target older than the version this run moved to, is this run's and completes.
        var latest = await _policies.GetCurrentAsync(organization, project, cancellationToken);
        var newerPending = latest.Rewrap is { CompletedAt: null } current
            && current != policy.Rewrap
            && (current.Protection != protection || !string.Equals(current.TargetKeyVersion, info.CurrentKeyVersion, StringComparison.Ordinal));
        await SaveAsync(organization, project, latest with { Rewrap = newerPending ? latest.Rewrap : status }, cancellationToken);
        await AuditAsync(organization, project, KeyValueAuditOperation.Rewrap, $"{protection} -> {info.CurrentKeyVersion}: {processed} envelope(s){(lastError is null ? string.Empty : $", last error: {lastError}")}", cancellationToken);
        return status;
    }

    // A policy has one re-wrap at a time, and that of a level that is turned off stays open until the level is on again. A
    // new version of another level's key is recorded only together with its own re-wrap, so a later check notices it again.
    private static bool IsRewrappingAnother(KeyValuePolicy policy, KeyValueProtection level)
    {
        return policy.Rewrap is { CompletedAt: null } open && open.Protection != level;
    }

    private static int? GetRemainingLifetime(RewrapRow row, DateTimeOffset now)
    {
        if (row.TimeToLive is null)
        {
            return null;
        }

        var expires = DateTimeOffset.FromUnixTimeSeconds(row.Timestamp).AddSeconds(row.TimeToLive.Value);
        return (int)Math.Max(1, (expires - now).TotalSeconds);
    }

    private async ValueTask<bool> IsOfferedAsync(KeyValueProtection protection, CancellationToken cancellationToken)
    {
        return (await _availability.GetForAsync(protection, cancellationToken)).IsOffered(protection);
    }

    private async Task<bool> RewrapOneAsync(OrganizationContainer repository, IKeyEncryptionProvider provider, KeyValueScope scope, KeyValuePolicy policy, RewrapRow row, CancellationToken cancellationToken)
    {
        var encrypted = row.Content.Encrypted!;
        var dataKey = await provider.UnwrapAsync(scope, policy, encrypted, cancellationToken);

        try
        {
            var wrapped = await provider.WrapAsync(scope, policy, dataKey, cancellationToken);
            var updated = encrypted with
            {
                KeyId = wrapped.KeyId,
                Algorithm = wrapped.Algorithm,
                WrappedKey = Base64Url.EncodeToString(wrapped.Value),
            };

            var operations = new List<PatchOperation> { PatchOperation.Set("/Content/Encrypted", updated) };
            var remaining = GetRemainingLifetime(row, _timeProvider.GetUtcNow());

            if (remaining is not null)
            {
                // a patch resets _ts, which the ttl counts from
                operations.Add(PatchOperation.Set("/ttl", remaining.Value));
            }

            try
            {
                await repository.Container.PatchItemAsync<object>(
                    row.Id,
                    repository.Key(row.PartitionKey),
                    operations,
                    new PatchItemRequestOptions { IfMatchEtag = row.ETag },
                    cancellationToken);
                return true;
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
            {
                // changed or expired meanwhile; the next run sees the new state
                return false;
            }
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    private async Task<KeyValuePolicy> SaveAsync(string organization, string project, KeyValuePolicy policy, CancellationToken cancellationToken)
    {
        // the policy of a deleted target is not saved (the store refuses it too)
        await EnsureActiveAsync(organization, project, cancellationToken);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return await _policies.SetAsync(organization, project, policy with
                {
                    Version = policy.Version + 1,
                    Modified = AuditStamp.Of(AuditActor.System, _timeProvider.GetUtcNow()),
                }, AccessCaller.System, cancellationToken);
            }
            catch (ConflictException exception) when (exception.ErrorCode == ErrorCodes.PolicyVersionMismatch && attempt < 2)
            {
                // a user or a first Standard write changed the policy meanwhile: take their version and keep our key
                // state, but never replace a key recorded meanwhile with the unknown key of an older copy
                var latest = await _policies.GetCurrentAsync(organization, project, cancellationToken);
                var hsm = policy.Hsm is null ? latest.Hsm : policy.Hsm with { Key = policy.Hsm.Key ?? latest.Hsm?.Key };
                policy = latest with { Standard = policy.Standard ?? latest.Standard, Hsm = hsm, Byok = policy.Byok, Rewrap = policy.Rewrap };
            }
        }

        throw new ConflictException($"The policy of '{organization}.{project}' keeps changing; the maintenance retries later.", ErrorCodes.PolicyVersionMismatch);
    }

    // Read fresh, right before a key is created or a policy or an envelope is written: TargetDeletedException when the
    // project, its organization or both are deleted, and NotFoundException when the project's point is gone (purged and
    // its stub expired, alone or with its organization), so no key is created under a purged name that no policy records.
    private async Task EnsureActiveAsync(string organization, string project, CancellationToken cancellationToken)
    {
        var state = await _deletionState.GetStateAsync(organization, project, allowCached: false, cancellationToken);
        state.EnsureActive();

        if (!state.ProjectExists)
        {
            throw new NotFoundException($"The project '{organization}.{project}' does not exist.");
        }
    }

    private async Task AuditAsync(string organization, string project, KeyValueAuditOperation operation, string? detail, CancellationToken cancellationToken)
    {
        if (_audit is null)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        await _audit.WriteAsync(organization, project, new KeyValueAuditEvent
        {
            Id = CosmosKeyValueAuditLog.NewId(now),
            Time = now,
            Operation = operation,
            Actor = AuditActor.System,
            Channel = KeyValueChannel.System,
            Detail = detail,
        }, cancellationToken);
    }

    private sealed record RewrapRow
    {
        [JsonProperty("id")]
        public required string Id { get; init; }

        public required string PartitionKey { get; init; }

        [JsonProperty("_etag")]
        public string? ETag { get; init; }

        [JsonProperty("ttl")]
        public int? TimeToLive { get; init; }

        [JsonProperty("_ts")]
        public long Timestamp { get; init; }

        public required StoredValue Content { get; init; }
    }
}
