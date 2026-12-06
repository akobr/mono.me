using System;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.ChangeEvents;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// A cursor of the deliveries of one view's events in the container events (spec 424-49, section 8.4): a webhook's, id
// whc.{webhook id}.{view} in the partition {project}.webhooks of its webhook, or the Event Grid cursor, id egc in the
// partition of the view's log ({project}.events.{view}), whose queries take only segments. No ttl: a view without changes
// keeps its place.
public record class ChangeEventCursorEntity
{
    public const string Kind = "event-cursor";
    public const string WebhookIdPrefix = "whc.";
    public const string EventGridId = "egc";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string Organization { get; init; }

    public required string PartitionKey { get; init; }

    public string RecordKind { get; init; } = Kind;

    public required string Project { get; init; }

    public required string View { get; init; }

    public required ChangeEventSink Sink { get; init; }

    // The GUID of the webhook (32 digits); null for Event Grid.
    public string? WebhookId { get; init; }

    public long DeliveredThrough { get; init; }

    public long StartedAfter { get; init; }

    public int Attempt { get; init; }

    public DateTimeOffset? RetryAt { get; init; }

    public ulong RetryGeneration { get; init; }

    // Read only: set by Cosmos DB, left out of a write (null).
    [JsonProperty("_etag")]
    [JsonPropertyName("_etag")]
    public string? ETag { get; init; }

    public static string GetWebhookCursorId(string webhookId, string view) => $"{GetWebhookCursorIdPrefix(webhookId)}{view}";

    // The view of a webhook cursor's id: what follows the prefix of its webhook.
    public static string GetWebhookCursorView(string webhookId, string id)
    {
        var prefix = GetWebhookCursorIdPrefix(webhookId);
        return id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..] : throw new ArgumentException($"'{id}' is no cursor of webhook {webhookId}.", nameof(id));
    }

    // Every cursor of the webhook starts with it: the GUID has a fixed length, so no other webhook's cursors do.
    public static string GetWebhookCursorIdPrefix(string webhookId) => $"{WebhookIdPrefix}{webhookId}.";
}
