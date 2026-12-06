using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.ChangeEvents;

// The webhooks of a project in the container events (spec 424-49, section 8.1): one item per webhook in the partition
// {project}.webhooks (id whk.{id}), next to the cursors of its deliveries (CosmosChangeEventCursorStore), so the delete of
// a webhook finds them in its own partition. Nothing is cached, and every write is guarded by the ETag of its read.
public sealed class CosmosWebhookEndpointStore : IWebhookEndpointStore
{
    private readonly IContainerRepositoryProvider _repositories;

    public CosmosWebhookEndpointStore(IContainerRepositoryProvider repositories)
    {
        _repositories = repositories;
    }

    public async Task<IReadOnlyList<WebhookEndpoint>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        var (repository, partition) = Open(organization, project);
        var query = repository.WithOrganization(
            new QueryDefinition("SELECT * FROM c WHERE c.Organization = @organization AND c.RecordKind = @kind")
                .WithParameter("@kind", WebhookEndpointEntity.Kind));
        var endpoints = new List<WebhookEndpoint>();

        try
        {
            using var iterator = repository.Container.GetItemQueryIterator<WebhookEndpointEntity>(query, requestOptions: repository.QueryOptions(partition));

            while (iterator.HasMoreResults)
            {
                var page = await iterator.ReadNextAsync(cancellationToken);
                endpoints.AddRange(page.Select(ToModel));
            }
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: false))
        {
            throw Missing(organization, project);
        }

        return endpoints
            .OrderBy(endpoint => endpoint.Created.At)
            .ThenBy(endpoint => endpoint.Id, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<int> CountAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        var (repository, partition) = Open(organization, project);
        var query = repository.WithOrganization(
            new QueryDefinition("SELECT VALUE COUNT(1) FROM c WHERE c.Organization = @organization AND c.RecordKind = @kind")
                .WithParameter("@kind", WebhookEndpointEntity.Kind));
        var count = 0;

        try
        {
            using var iterator = repository.Container.GetItemQueryIterator<int>(query, requestOptions: repository.QueryOptions(partition));

            while (iterator.HasMoreResults)
            {
                count += (await iterator.ReadNextAsync(cancellationToken)).Sum();
            }
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: false))
        {
            throw Missing(organization, project);
        }

        return count;
    }

    public async Task<WebhookEndpoint?> GetAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        if (!WebhookService.IsValidId(id))
        {
            return null;
        }

        var (repository, partition) = Open(organization, project);

        try
        {
            var response = await repository.Container.ReadItemAsync<WebhookEndpointEntity>(
                WebhookEndpointEntity.GetId(id),
                repository.Key(partition),
                cancellationToken: cancellationToken);
            return ToModel(response.Resource) with { ETag = response.ETag };
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: true))
        {
            throw Missing(organization, project);
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<WebhookEndpoint> CreateAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var (repository, partition) = Open(endpoint.Organization, endpoint.Project);

        try
        {
            var response = await repository.Container.CreateItemAsync(
                ToEntity(endpoint, repository.Organization, partition),
                repository.Key(partition),
                new ItemRequestOptions { EnableContentResponseOnWrite = false },
                cancellationToken);
            return endpoint with { ETag = response.ETag };
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: true))
        {
            throw Missing(endpoint.Organization, endpoint.Project);
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConflictException($"The webhook '{endpoint.Id}' exists already.");
        }
    }

    public async Task<WebhookEndpoint?> TryReplaceAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (string.IsNullOrEmpty(endpoint.ETag))
        {
            throw new ArgumentException("A webhook is replaced only with the ETag of its read.", nameof(endpoint));
        }

        var (repository, partition) = Open(endpoint.Organization, endpoint.Project);

        try
        {
            var response = await repository.Container.ReplaceItemAsync(
                ToEntity(endpoint, repository.Organization, partition),
                WebhookEndpointEntity.GetId(endpoint.Id),
                repository.Key(partition),
                new ItemRequestOptions { IfMatchEtag = endpoint.ETag, EnableContentResponseOnWrite = false },
                cancellationToken);
            return endpoint with { ETag = response.ETag };
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: true))
        {
            throw Missing(endpoint.Organization, endpoint.Project);
        }
        catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // The webhook first: a delivery that reads it afterwards finds it gone and stops, and a cursor write checks it in the
    // same batch, so no cursor is written after this delete. The sweep then runs in the session of the delete, which sees
    // every cursor written before it.
    public async Task<bool> DeleteAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        if (!WebhookService.IsValidId(id))
        {
            return false;
        }

        var (repository, partition) = Open(organization, project);
        string? sessionToken;

        using (var response = await repository.Container.DeleteItemStreamAsync(WebhookEndpointEntity.GetId(id), repository.Key(partition), cancellationToken: cancellationToken))
        {
            EventsContainerResponses.ThrowIfContainerIsMissing(response, Place(organization, project), isPointRead: true);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }

            response.EnsureSuccessStatusCode();
            sessionToken = response.Headers.Session;
        }

        await DeleteCursorsAsync(repository, partition, id, views: null, sessionToken, cancellationToken);
        return true;
    }

    // The cursors of the webhook's views that the predicate picks (every one without it) in its partition, each deleted on
    // its own; one deleted meanwhile is gone already.
    internal static async Task DeleteCursorsAsync(
        OrganizationContainer repository,
        string partition,
        string webhookId,
        Func<string, bool>? views,
        string? sessionToken,
        CancellationToken cancellationToken)
    {
        var query = repository.WithOrganization(
            new QueryDefinition("SELECT VALUE c.id FROM c WHERE c.Organization = @organization AND c.RecordKind = @kind AND STARTSWITH(c.id, @prefix)")
                .WithParameter("@kind", ChangeEventCursorEntity.Kind)
                .WithParameter("@prefix", ChangeEventCursorEntity.GetWebhookCursorIdPrefix(webhookId)));
        var options = repository.QueryOptions(partition);
        options.SessionToken = sessionToken;
        var ids = new List<string>();

        try
        {
            using var iterator = repository.Container.GetItemQueryIterator<string>(query, requestOptions: options);

            while (iterator.HasMoreResults)
            {
                ids.AddRange(await iterator.ReadNextAsync(cancellationToken));
            }
        }
        catch (CosmosException exception) when (IsContainerMissing(exception, isPointRead: false))
        {
            throw EventsContainerResponses.ContainerMissing($"The webhooks of {repository.Organization}/{partition}");
        }

        foreach (var id in ids.Where(id => views is null || views(ChangeEventCursorEntity.GetWebhookCursorView(webhookId, id))))
        {
            using var response = await repository.Container.DeleteItemStreamAsync(id, repository.Key(partition), cancellationToken: cancellationToken);

            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
            }
        }
    }

    internal static bool IsContainerMissing(CosmosException exception, bool isPointRead)
    {
        return exception.StatusCode == HttpStatusCode.NotFound
               && (isPointRead
                   ? exception.SubStatusCode == EventsContainerResponses.OwnerResourceNotFound
                   : exception.SubStatusCode != EventsContainerResponses.ReadSessionNotAvailable);
    }

    private static string Place(string organization, string project) => $"The webhooks of {organization}/{project}";

    private static FeatureNotConfiguredException Missing(string organization, string project)
    {
        return EventsContainerResponses.ContainerMissing(Place(organization, project));
    }

    private static WebhookEndpoint ToModel(WebhookEndpointEntity entity)
    {
        return new WebhookEndpoint
        {
            Organization = entity.Organization,
            Project = entity.Project,
            Id = entity.WebhookId,
            Url = entity.Url,
            UrlVersion = entity.UrlVersion,
            UrlHost = entity.UrlHost,
            UrlFingerprint = entity.UrlFingerprint,
            Endpoint = entity.Endpoint,
            Description = entity.Description,
            Views = entity.Views ?? [],
            Types = entity.Types ?? [],
            IncludeActor = entity.IncludeActor,
            Enabled = entity.Enabled,
            DisabledReason = entity.DisabledReason,
            FailedDeliveries = entity.FailedDeliveries,
            LastFailure = entity.LastFailure,
            Generation = entity.Generation,
            PausedUntil = entity.PausedUntil,
            Secret = entity.Secret,
            SecretVersion = entity.SecretVersion,
            PreviousSecret = entity.PreviousSecret,
            Protection = entity.Protection,
            Created = entity.Created,
            Modified = entity.Modified,
            ETag = entity.ETag,
        };
    }

    private static WebhookEndpointEntity ToEntity(WebhookEndpoint endpoint, string organization, string partition)
    {
        if (!WebhookService.IsValidId(endpoint.Id))
        {
            throw new ArgumentException($"'{endpoint.Id}' is not a webhook id.", nameof(endpoint));
        }

        return new WebhookEndpointEntity
        {
            Id = WebhookEndpointEntity.GetId(endpoint.Id),
            Organization = organization,
            PartitionKey = partition,
            Project = endpoint.Project,
            WebhookId = endpoint.Id,
            Url = endpoint.Url,
            UrlVersion = endpoint.UrlVersion,
            UrlHost = endpoint.UrlHost,
            UrlFingerprint = endpoint.UrlFingerprint,
            Endpoint = endpoint.Endpoint,
            Description = endpoint.Description,
            Views = endpoint.Views,
            Types = endpoint.Types,
            IncludeActor = endpoint.IncludeActor,
            Enabled = endpoint.Enabled,
            DisabledReason = endpoint.DisabledReason,
            FailedDeliveries = endpoint.FailedDeliveries,
            LastFailure = endpoint.LastFailure,
            Generation = endpoint.Generation,
            PausedUntil = endpoint.PausedUntil,
            Secret = endpoint.Secret,
            SecretVersion = endpoint.SecretVersion,
            PreviousSecret = endpoint.PreviousSecret,
            Protection = endpoint.Protection,
            Created = endpoint.Created,
            Modified = endpoint.Modified,
        };
    }

    private (OrganizationContainer Repository, string Partition) Open(string organization, string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return (_repositories.GetEventsContainer(organization), PartitionKeys.GetWebhooks(project));
    }
}
