using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.ChangeEvents;

// The cursors of the deliveries in the container events (spec 424-49, section 8.4): a webhook's next to the webhook, in
// {project}.webhooks (id whc.{id}.{view}), and Event Grid's in the partition of the view's log (id egc). Every write is a
// create, or a replace with the ETag of the read. A webhook cursor is written in one batch with a read of its webhook,
// so it is never written once its webhook is gone (the delete of the webhook sweeps the cursors after it).
public sealed class CosmosChangeEventCursorStore : IChangeEventCursorStore
{
    private readonly IContainerRepositoryProvider _repositories;

    public CosmosChangeEventCursorStore(IContainerRepositoryProvider repositories)
    {
        _repositories = repositories;
    }

    public async Task<ChangeEventCursor?> GetAsync(ChangeEventCursorKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var place = Locate(key);

        try
        {
            var response = await place.Repository.Container.ReadItemAsync<ChangeEventCursorEntity>(
                place.Id,
                place.Repository.Key(place.Partition),
                cancellationToken: cancellationToken);
            return ToModel(key, response.Resource) with { ETag = response.ETag };
        }
        catch (CosmosException exception) when (CosmosWebhookEndpointStore.IsContainerMissing(exception, isPointRead: true))
        {
            throw Missing(key);
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<ChangeEventCursor?> TrySaveAsync(ChangeEventCursor cursor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        var key = cursor.Key;
        var place = Locate(key);
        var entity = new ChangeEventCursorEntity
        {
            Id = place.Id,
            Organization = place.Repository.Organization,
            PartitionKey = place.Partition,
            Project = key.Project,
            View = key.View,
            Sink = key.Sink,
            WebhookId = key.WebhookId,
            DeliveredThrough = cursor.DeliveredThrough,
            StartedAfter = cursor.StartedAfter,
            Attempt = cursor.Attempt,
            RetryAt = cursor.RetryAt,
            RetryGeneration = cursor.RetryGeneration,
        };
        var batch = place.Repository.Container.CreateTransactionalBatch(place.Repository.Key(place.Partition));

        // the webhook must still exist when the cursor is written: a failed read fails the batch (404)
        if (key.Sink == ChangeEventSink.Webhook)
        {
            batch.ReadItem(WebhookEndpointEntity.GetId(key.WebhookId!), new TransactionalBatchItemRequestOptions { EnableContentResponseOnWrite = false });
        }

        if (cursor.ETag is null)
        {
            batch.CreateItem(entity, new TransactionalBatchItemRequestOptions { EnableContentResponseOnWrite = false });
        }
        else
        {
            batch.ReplaceItem(entity.Id, entity, new TransactionalBatchItemRequestOptions { IfMatchEtag = cursor.ETag, EnableContentResponseOnWrite = false });
        }

        TransactionalBatchResponse response;

        // A batch answers a missing item with its response; it throws a 404 only when it cannot resolve the container.
        try
        {
            response = await batch.ExecuteAsync(cancellationToken);
        }
        catch (CosmosException exception) when (CosmosWebhookEndpointStore.IsContainerMissing(exception, isPointRead: false))
        {
            throw Missing(key);
        }

        using var disposing = response;
        EventsContainerResponses.ThrowIfContainerIsMissing(response, Place(key));

        if (response.IsSuccessStatusCode)
        {
            return cursor with { ETag = response[response.Count - 1].ETag };
        }

        // another worker created, moved or deleted the cursor first, or the webhook is gone
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return null;
        }

        throw new CosmosException(
            $"The cursor of {key} could not be written: {(int)response.StatusCode} {response.ErrorMessage}",
            response.StatusCode,
            0,
            response.ActivityId,
            response.RequestCharge);
    }

    public Task DeleteWebhookCursorsAsync(
        string organization,
        string project,
        string webhookId,
        Func<string, bool>? views = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);

        return CosmosWebhookEndpointStore.DeleteCursorsAsync(
            _repositories.GetEventsContainer(organization),
            PartitionKeys.GetWebhooks(project),
            webhookId,
            views,
            sessionToken: null,
            cancellationToken);
    }

    private static string Place(ChangeEventCursorKey key) => $"The cursor of {key}";

    private static FeatureNotConfiguredException Missing(ChangeEventCursorKey key)
    {
        return EventsContainerResponses.ContainerMissing(Place(key));
    }

    private static ChangeEventCursor ToModel(ChangeEventCursorKey key, ChangeEventCursorEntity entity)
    {
        return new ChangeEventCursor
        {
            Key = key,
            DeliveredThrough = entity.DeliveredThrough,
            StartedAfter = entity.StartedAfter,
            Attempt = entity.Attempt,
            RetryAt = entity.RetryAt,
            RetryGeneration = entity.RetryGeneration,
        };
    }

    private CursorPlace Locate(ChangeEventCursorKey key)
    {
        var repository = _repositories.GetEventsContainer(key.Organization);

        return key.Sink switch
        {
            ChangeEventSink.Webhook => new CursorPlace(
                repository,
                PartitionKeys.GetWebhooks(key.Project),
                ChangeEventCursorEntity.GetWebhookCursorId(key.WebhookId!, key.View)),
            ChangeEventSink.EventGrid => new CursorPlace(
                repository,
                PartitionKeys.GetEvents(key.Project, key.View),
                ChangeEventCursorEntity.EventGridId),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key.Sink, "Unknown sink of change events."),
        };
    }

    private sealed record class CursorPlace(OrganizationContainer Repository, string Partition, string Id);
}
