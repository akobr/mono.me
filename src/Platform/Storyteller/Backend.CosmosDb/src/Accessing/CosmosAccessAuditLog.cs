using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Entities.KeyValues;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Accessing;

// The access audit trail of an organization, read where its records are written: core "access" (memberships, access
// points, policies) and the organization's partitions of organizations (machines, shared certificates, trusted issuers).
// Keyset paging on the id, whose order is the time order, merges both sources without skipping or repeating a record:
// a page is the newest records below the last id of the page before, and the token carries only that id.
public partial class CosmosAccessAuditLog : IAccessAuditLog
{
    private const string TokenVersion = "1";
    private const int MaxTokenIdLength = 128;
    private const string InvalidTokenMessage = "The continuation token is not one of the access audit; start again without it.";

    private readonly IContainerRepositoryProvider _repositoryProvider;

    public CosmosAccessAuditLog(IContainerRepositoryProvider repositoryProvider)
    {
        _repositoryProvider = repositoryProvider;
    }

    public async Task<AccessAuditResponse> QueryAsync(string organization, AccessAuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentNullException.ThrowIfNull(query);

        var pageSize = Math.Clamp(query.PageSize, 1, AccessAuditQuery.MaxPageSize);
        var before = DecodeToken(query.ContinuationToken);

        // One more than a page from each source tells whether another page follows.
        var take = pageSize + 1;
        var core = _repositoryProvider.GetCore();
        var since = await ReadSinceAsync(core.Container, organization, query.Project, cancellationToken);
        var definition = BuildQuery(organization, query, before, take, since);

        var coreRecords = ReadAsync(
            core.Container,
            definition,
            new QueryRequestOptions { PartitionKey = new PartitionKey(AccessPointEntity.Partition), MaxItemCount = take },
            take,
            isMissingEmpty: false,
            cancellationToken);

        // The organization as the key prefix routes the query to its physical partitions; the predicate on
        // c.Organization isolates it.
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var organizationRecords = ReadAsync(
            repository.Container,
            definition,
            repository.QueryOptions(maxItemCount: take),
            take,
            isMissingEmpty: true,
            cancellationToken);

        var merged = (await coreRecords)
            .Concat(await organizationRecords)
            .OrderByDescending(record => record.Id, StringComparer.Ordinal)
            .Take(take)
            .ToList();
        var page = merged.Take(pageSize).ToList();

        return new AccessAuditResponse
        {
            Items = page.Select(record => record.ToEntry()).ToList(),
            ContinuationToken = merged.Count > pageSize ? EncodeToken(page[^1].Id) : null,
            Count = page.Count,
        };
    }

    public static string EncodeToken(string lastId)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes($"{TokenVersion}:{lastId}"))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    // The last id of the page before, or null for the first page. InvalidQuery for anything this log did not issue.
    public static string? DecodeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string text;

        try
        {
            var base64 = token.Trim().Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
            text = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        }
        catch (FormatException)
        {
            throw new InvalidInputException(InvalidTokenMessage, ErrorCodes.InvalidQuery);
        }

        var separator = text.IndexOf(':', StringComparison.Ordinal);

        if (separator < 0
            || !string.Equals(text[..separator], TokenVersion, StringComparison.Ordinal)
            || text.Length - separator - 1 > MaxTokenIdLength
            || !RecordId().IsMatch(text[(separator + 1)..]))
        {
            throw new InvalidInputException(InvalidTokenMessage, ErrorCodes.InvalidQuery);
        }

        return text[(separator + 1)..];
    }

    // The trail of an organization or project starts when its access point was created: a later target of a purged name
    // never reads its predecessor's records (they stay in the storage until they expire). Null for points created
    // before CreatedAt was recorded, and for a missing point.
    private static async Task<DateTimeOffset?> ReadSinceAsync(Container core, string organization, string? project, CancellationToken cancellationToken)
    {
        var partitionKey = new PartitionKey(AccessPointEntity.Partition);
        var items = new List<(string, PartitionKey)> { ($"{AccessPointEntity.IdPrefix}{organization}", partitionKey) };

        if (!string.IsNullOrWhiteSpace(project))
        {
            items.Add(($"{AccessPointEntity.IdPrefix}{organization}.{project.Trim()}", partitionKey));
        }

        using var response = await core.ReadManyItemsStreamAsync(items, cancellationToken: cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await JsonSerializer.DeserializeAsync<PointCreationPage>(response.Content, cancellationToken: cancellationToken);

        return page?.Documents?
            .Select(point => point.CreatedAt)
            .Where(createdAt => createdAt is not null)
            .Max();
    }

    private static QueryDefinition BuildQuery(string organization, AccessAuditQuery query, string? before, int take, DateTimeOffset? since)
    {
        // The prefix alone is not a type: the documents of a view named "aca" start with it too. Only the records have
        // AccessPointKey and Action.
        var text = new StringBuilder(
            "SELECT TOP @take * FROM c WHERE STARTSWITH(c.id, @prefix) AND c.Organization = @organization"
            + " AND IS_DEFINED(c.AccessPointKey) AND IS_DEFINED(c.Action)");

        if (!string.IsNullOrWhiteSpace(query.Project))
        {
            text.Append(" AND c.Project = @project");
        }

        if (query.Action is not null)
        {
            text.Append(" AND c.Action = @action");
        }

        if (!string.IsNullOrWhiteSpace(query.Target))
        {
            text.Append(" AND c.Target.Id = @target");
        }

        if (query.From is not null)
        {
            text.Append(" AND c.Time >= @from");
        }

        if (query.To is not null)
        {
            text.Append(" AND c.Time <= @to");
        }

        if (since is not null)
        {
            text.Append(" AND c.Time >= @since");
        }

        if (before is not null)
        {
            text.Append(" AND c.id < @before");
        }

        text.Append(" ORDER BY c.id DESC");

        return new QueryDefinition(text.ToString())
            .WithParameter("@take", take)
            .WithParameter("@prefix", AccessAuditEntity.IdPrefix)
            .WithParameter(OrganizationContainer.OrganizationParameter, organization)
            .WithParameter("@project", query.Project?.Trim())
            .WithParameter("@action", query.Action?.ToString())
            .WithParameter("@target", query.Target?.Trim())
            .WithParameter("@from", query.From is null ? null : KeyValueAuditEntity.FormatTime(query.From.Value))
            .WithParameter("@to", query.To is null ? null : KeyValueAuditEntity.FormatTime(query.To.Value))
            .WithParameter("@since", since is null ? null : KeyValueAuditEntity.FormatTime(since.Value))
            .WithParameter("@before", before);
    }

    private static async Task<List<AccessAuditEntity>> ReadAsync(
        Container container,
        QueryDefinition definition,
        QueryRequestOptions options,
        int take,
        bool isMissingEmpty,
        CancellationToken cancellationToken)
    {
        var records = new List<AccessAuditEntity>();

        try
        {
            using var iterator = container.GetItemQueryIterator<AccessAuditEntity>(definition, requestOptions: options);

            while (iterator.HasMoreResults && records.Count < take)
            {
                records.AddRange(await iterator.ReadNextAsync(cancellationToken));
            }
        }
        catch (CosmosException exception) when (isMissingEmpty && exception.StatusCode == HttpStatusCode.NotFound)
        {
            // No container organizations yet: no records of machines, issuers or certificates. A missing core is an
            // error, never an empty trail.
            return records;
        }

        return records;
    }

    [GeneratedRegex(@"^aca\.[0-9]{21}\.[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RecordId();

    // Only when the access points were created.
    private sealed record PointCreation(DateTimeOffset? CreatedAt);

    private sealed record PointCreationPage(List<PointCreation>? Documents);
}
