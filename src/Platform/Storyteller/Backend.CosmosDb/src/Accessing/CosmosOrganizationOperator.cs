using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Accessing;

// Reads and writes the access partition of core only: it creates no database, no container and no organization.
public sealed class CosmosOrganizationOperator : IOrganizationOperator
{
    private const int MaxAttempts = 3;

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly AccessAuditRecords _audit;
    private readonly TimeProvider _timeProvider;

    public CosmosOrganizationOperator(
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

    public async Task<OrganizationTypeChange> SetTypeAsync(string organization, string type, string? accountId = null)
    {
        type = OrganizationTypeRules.Parse(type);

        if (type != OrganizationTypes.Personal && accountId is not null)
        {
            throw new InvalidInputException("Only a personal organization belongs to an account.", ErrorCodes.InvalidOrganizationType);
        }

        var container = _repositoryProvider.GetCore().Container;

        for (var attempt = 1; ; attempt++)
        {
            var (entity, eTag) = await ReadAsync<AccessPointEntity>(container, $"{AccessPointEntity.IdPrefix}{organization}");

            // The stub a purge leaves only keeps the name for a while.
            if (entity is null || !entity.IsOrganization() || entity.IsStub())
            {
                throw new NotFoundException($"The organization '{organization}' doesn't exist.");
            }

            // As every other change of a deleted organization: its Owner restores it first.
            await DeletedAccessPoints.EnsureActiveAsync(container, entity, _serializerOptions);

            var previous = OrganizationTypeRules.Of(entity.Type);

            if (previous == type)
            {
                if (accountId is not null && entity.PersonalAccountId != accountId)
                {
                    throw new InvalidInputException(
                        $"The organization '{organization}' is the personal one of '{entity.PersonalAccountId}' already.",
                        ErrorCodes.InvalidOrganizationType);
                }

                return new OrganizationTypeChange(organization, previous, type, entity.PersonalAccountId)
                {
                    IsAccountRepaired = type == OrganizationTypes.Personal
                        && entity.PersonalAccountId is { } holderId
                        && await NameOnAccountAsync(container, holderId, organization),
                };
            }

            var batch = container.CreateTransactionalBatch(new PartitionKey(AccessPointEntity.Partition));
            AccessAuditTarget? target = null;
            string? ownerId = null;

            if (type == OrganizationTypes.Personal)
            {
                ownerId = OwnerOf(entity, accountId);
                var (account, accountETag) = await ReadAsync<AccountEntity>(container, ownerId);

                if (account is null)
                {
                    throw OrganizationTypeRules.PersonalOrganizationNeedsAccount(ownerId);
                }

                await EnsureNoOtherAsync(container, account, organization);

                // Replaced with its ETag also when the name stays, so a personal organization created at the same time
                // fails this batch or is failed by it.
                batch.ReplaceItem(
                    account.Id,
                    account with { PersonalOrganization = organization },
                    new TransactionalBatchItemRequestOptions { IfMatchEtag = accountETag });
                target = AccessAuditTarget.Account(ownerId, string.IsNullOrWhiteSpace(account.Name) ? account.UserName : account.Name);
            }

            var updated = entity with { Type = type, TypeChangedAt = _timeProvider.GetUtcNow(), PersonalAccountId = ownerId };
            using var response = await batch
                .ReplaceItem(updated.Id, updated, new TransactionalBatchItemRequestOptions { IfMatchEtag = eTag })
                .CreateItem(_audit.ForAccessPoint(organization, new AccessAuditChange(AccessAuditAction.OrganizationTypeChanged, AccessCaller.System)
                {
                    Target = target,
                    OldValue = previous,
                    NewValue = type,
                    Detail = "By the operator of the platform.",
                }))
                .ExecuteAsync();

            if (response.IsSuccessStatusCode)
            {
                return new OrganizationTypeChange(organization, previous, type, ownerId);
            }

            // The API changed the organization or the account in between: read both again.
            if (!response.Failed(HttpStatusCode.PreconditionFailed))
            {
                response.ThrowIfFailed($"Changing the type of the organization '{organization}'");
            }

            if (attempt >= MaxAttempts)
            {
                throw ChangedConcurrently(organization);
            }
        }
    }

    // The account of an organization that is personal already must name it, or its Owner could create a second one. An API
    // from before the types drops the name when it writes the account. Returns whether there was something to write.
    private async Task<bool> NameOnAccountAsync(Container container, string accountId, string organization)
    {
        var (account, eTag) = await ReadAsync<AccountEntity>(container, accountId);

        if (account is null || account.PersonalOrganization == organization)
        {
            return false;
        }

        await EnsureNoOtherAsync(container, account, organization);

        try
        {
            await container.ReplaceItemAsync(
                account with { PersonalOrganization = organization },
                account.Id,
                new PartitionKey(AccessPointEntity.Partition),
                new ItemRequestOptions { IfMatchEtag = eTag });
            return true;
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw ChangedConcurrently(organization);
        }
    }

    // The name on an account counts only while that organization is still its personal one.
    private async Task EnsureNoOtherAsync(Container container, AccountEntity account, string organization)
    {
        if (account.PersonalOrganization is not { } name || name == organization)
        {
            return;
        }

        var (other, _) = await ReadAsync<AccessPointEntity>(container, $"{AccessPointEntity.IdPrefix}{name}");

        if (other?.IsPersonalOf(account.Id) == true)
        {
            throw OrganizationTypeRules.PersonalOrganizationExists(account.Id, name, other.Deletion?.PurgeAfter);
        }
    }

    private static ConflictException ChangedConcurrently(string organization)
    {
        return new ConflictException($"The organization '{organization}' was changed concurrently, try again.", ErrorCodes.Conflict);
    }

    private static string OwnerOf(AccessPointEntity organization, string? accountId)
    {
        var owners = organization.AccessMap
            .Where(pair => pair.Value == AccountRole.Owner)
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (accountId is not null)
        {
            return owners.Contains(accountId, StringComparer.Ordinal)
                ? accountId
                : throw new InvalidInputException($"The account '{accountId}' is no Owner of the organization '{organization.Key}'.", ErrorCodes.InvalidOrganizationType);
        }

        return owners.Count == 1
            ? owners[0]
            : throw new InvalidInputException(
                $"The organization '{organization.Key}' has {owners.Count} Owners: name the account it belongs to.",
                ErrorCodes.InvalidOrganizationType);
    }

    private Task<(TEntity? Item, string? ETag)> ReadAsync<TEntity>(Container container, string id)
        where TEntity : class
    {
        return container.TryReadItemWithETagAsync(
            id,
            new PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<TEntity>(_serializerOptions));
    }
}
