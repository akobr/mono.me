using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Accessing;

// The write consents in the main partition of the core container, next to the access points and the access audit, so a
// consent, its request and its audit record change in one batch. Nothing is cached: a revoked consent must stop the next
// write on every instance.
public sealed class CosmosWriteConsentService : IWriteConsentService
{
    private const int MaxAttempts = 3;

    private static readonly PartitionKey Partition = new(AccessPointEntity.Partition);

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly AccessAuditRecords _audit;
    private readonly TimeProvider _timeProvider;

    public CosmosWriteConsentService(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        AccessAuditRecords? audit = null,
        TimeProvider? timeProvider = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _audit = audit ?? AccessAuditRecords.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private Container Container => _repositoryProvider.GetCore().Container;

    public async Task<WriteConsentRequest> RequestAsync(WriteConsentParty party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);

        for (var attempt = 1; ; attempt++)
        {
            var (waiting, eTag) = await ReadAsync<WriteConsentRequestEntity>(WriteConsentRequestEntity.IdOf(party), cancellationToken);
            var now = _timeProvider.GetUtcNow();
            var code = waiting is not null && waiting.ExpiresAt > now ? waiting.Code : WriteConsentRules.NewCode();
            var entity = WriteConsentRequestEntity.Create(party, code, now + WriteConsentRules.RequestLifetime, now);

            try
            {
                if (waiting is null)
                {
                    await Container.CreateItemAsync(entity, Partition, cancellationToken: cancellationToken);
                }
                else
                {
                    await Container.ReplaceItemAsync(entity, entity.Id, Partition, new ItemRequestOptions { IfMatchEtag = eTag }, cancellationToken);
                }

                return entity.ToRequest();
            }
            catch (CosmosException exception) when (attempt < MaxAttempts
                && exception.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
            {
                // The app asked twice at once, or the person approved in this moment: read again.
            }
        }
    }

    public async Task<WriteConsentRequest?> FindRequestAsync(string accountId, string code, CancellationToken cancellationToken = default)
    {
        return (await FindAsync(accountId, code, cancellationToken))?.ToRequest();
    }

    public async Task<WriteConsent?> ApproveAsync(string accountId, string code, TimeSpan validity, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(validity, TimeSpan.Zero);

        for (var attempt = 1; ; attempt++)
        {
            if (await FindAsync(accountId, code, cancellationToken) is not { } found)
            {
                return null;
            }

            // The query gives no ETag, and the document may have changed since: only the one read now is used up.
            var (request, requestETag) = await ReadAsync<WriteConsentRequestEntity>(found.Id, cancellationToken);

            if (request is null || !IsWaiting(request, accountId, found.Code))
            {
                return null;
            }

            var party = request.ToParty();
            var project = await CosmosDeletionStateReader.ReadStateAsync(Container, party.Organization, party.Project, _serializerOptions, cancellationToken);
            project.EnsureActive();

            if (!project.ProjectExists)
            {
                return null;
            }

            var now = _timeProvider.GetUtcNow();
            var (earlier, earlierETag) = await ReadAsync<WriteConsentEntity>(WriteConsentEntity.IdOf(party), cancellationToken);
            var consent = WriteConsentEntity.Create(party, project, now + validity, now);
            var record = _audit.ForAccessPoint(party.AccessPointKey, new AccessAuditChange(AccessAuditAction.WriteConsentGiven, caller)
            {
                Target = AccessAuditTarget.ClientApp(party.ClientId),
                OldValue = earlier is not null && earlier.ExpiresAt > now && earlier.IsFor(project) ? ValueOf(earlier) : null,
                NewValue = ValueOf(consent),
            });

            // The request goes in the same batch, so its code works once.
            var batch = Container.CreateTransactionalBatch(Partition)
                .DeleteItem(request.Id, new TransactionalBatchItemRequestOptions { IfMatchEtag = requestETag });
            batch = earlier is null
                ? batch.CreateItem(consent)
                : batch.ReplaceItem(consent.Id, consent, new TransactionalBatchItemRequestOptions { IfMatchEtag = earlierETag });
            using var response = await batch.CreateItem(record).ExecuteAsync(cancellationToken);

            if (IsChangedMeanwhile(response) && attempt < MaxAttempts)
            {
                continue;
            }

            response.ThrowIfFailed($"Giving the write consent {consent.Id}");
            return consent.ToConsent();
        }
    }

    public async Task<IReadOnlyList<WriteConsent>> GetConsentsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var query = new QueryDefinition("SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND c.AccountId = @accountId")
            .WithParameter("@prefix", WriteConsentEntity.IdPrefix)
            .WithParameter("@accountId", accountId);

        return (await QueryAsync<WriteConsentEntity>(query, cancellationToken))
            .Where(entity => entity.ExpiresAt > now)
            .OrderByDescending(entity => entity.GivenAt)
            .ThenBy(entity => entity.Id, StringComparer.Ordinal)
            .Select(entity => entity.ToConsent())
            .ToList();
    }

    public async Task<bool> RevokeAsync(string accountId, string consentId, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);

        // The id comes from a route: only a hash names a document.
        if (consentId.Length != 64 || !consentId.All(char.IsAsciiHexDigitLower))
        {
            return false;
        }

        var id = $"{WriteConsentEntity.IdPrefix}{consentId}";

        for (var attempt = 1; ; attempt++)
        {
            var (consent, eTag) = await ReadAsync<WriteConsentEntity>(id, cancellationToken);

            // Another account's consent is as unknown as none.
            if (consent is null
                || !string.Equals(consent.AccountId, accountId, StringComparison.Ordinal)
                || consent.ExpiresAt <= _timeProvider.GetUtcNow())
            {
                return false;
            }

            using var response = await Container.CreateTransactionalBatch(Partition)
                .DeleteItem(id, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag })
                .CreateItem(_audit.ForAccessPoint(consent.AccessPointKey, new AccessAuditChange(AccessAuditAction.WriteConsentRevoked, caller)
                {
                    Target = AccessAuditTarget.ClientApp(consent.ClientId),
                    OldValue = ValueOf(consent),
                }))
                .ExecuteAsync(cancellationToken);

            if (IsChangedMeanwhile(response) && attempt < MaxAttempts)
            {
                continue;
            }

            response.ThrowIfFailed($"Revoking the write consent {id}");
            return true;
        }
    }

    public async Task<WriteConsent?> FindConsentAsync(WriteConsentParty party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);

        var (consent, _) = await ReadAsync<WriteConsentEntity>(WriteConsentEntity.IdOf(party), cancellationToken);

        // The parts are compared too, not only their hash.
        if (consent is null
            || consent.ExpiresAt <= _timeProvider.GetUtcNow()
            || WriteConsentEntity.PartyOf(consent.AccountId, consent.ActorId, consent.ClientId, consent.AccessPointKey) != party)
        {
            return null;
        }

        // The project last: without a consent there is nothing to compare it with.
        var project = await CosmosDeletionStateReader.ReadStateAsync(Container, party.Organization, party.Project, _serializerOptions, cancellationToken);
        return consent.IsFor(project) ? consent.ToConsent() : null;
    }

    private static string ValueOf(WriteConsentEntity consent)
    {
        return AccessAuditValues.WriteConsent(consent.ActorId, consent.ExpiresAt);
    }

    private static bool IsChangedMeanwhile(TransactionalBatchResponse response)
    {
        return response.Failed(HttpStatusCode.PreconditionFailed)
            || response.Failed(HttpStatusCode.NotFound)
            || response.Failed(HttpStatusCode.Conflict);
    }

    private bool IsWaiting(WriteConsentRequestEntity request, string accountId, string code)
    {
        return string.Equals(request.AccountId, accountId, StringComparison.Ordinal)
            && string.Equals(request.Code, code, StringComparison.Ordinal)
            && request.ExpiresAt > _timeProvider.GetUtcNow();
    }

    private async Task<WriteConsentRequestEntity?> FindAsync(string accountId, string code, CancellationToken cancellationToken)
    {
        if (WriteConsentRules.NormalizeCode(code) is not { } normalized)
        {
            return null;
        }

        var query = new QueryDefinition("SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND c.AccountId = @accountId AND c.Code = @code")
            .WithParameter("@prefix", WriteConsentRequestEntity.IdPrefix)
            .WithParameter("@accountId", accountId)
            .WithParameter("@code", normalized);

        var waiting = (await QueryAsync<WriteConsentRequestEntity>(query, cancellationToken))
            .Where(request => IsWaiting(request, accountId, normalized))
            .ToList();

        // Two requests of the account can draw the same code. It doesn't say then which app the person means, so it finds
        // none: the page never shows one app and lets another write.
        return waiting is [var only] ? only : null;
    }

    // Unlike TryReadItemWithETagAsync, an error of the storage throws as one: this read decides whether a write may pass.
    private async Task<(TEntity? Entity, string? ETag)> ReadAsync<TEntity>(string id, CancellationToken cancellationToken)
        where TEntity : class
    {
        using var response = await Container.ReadItemStreamAsync(id, Partition, cancellationToken: cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, null);
        }

        response.EnsureSuccessStatusCode();
        return (response.Content.DeserializeSystemTextJson<TEntity>(_serializerOptions), response.Headers.ETag);
    }

    private async Task<List<TEntity>> QueryAsync<TEntity>(QueryDefinition query, CancellationToken cancellationToken)
    {
        using var iterator = Container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = Partition });
        var result = new List<TEntity>();

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = await JsonSerializer.DeserializeAsync<QueryPage<TEntity>>(response.Content, _serializerOptions, cancellationToken);
            result.AddRange(page?.Documents ?? []);
        }

        return result;
    }

    private sealed record QueryPage<TEntity>(List<TEntity>? Documents);
}
