using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.KeyValues.Protection;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.ChangeEvents;

// A webhook of a project in the container events (spec 424-49, section 8.1): partition {project}.webhooks, id
// whk.{webhook id}, next to the cursors of its deliveries. Its URL and signing secret are stored protected, never in plain
// text; UrlHost, UrlFingerprint and Endpoint are what logs and the API may show of the URL.
public record class WebhookEndpointEntity
{
    public const string Kind = "webhook";
    public const string IdPrefix = "whk.";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string Organization { get; init; }

    // {project}.webhooks
    public required string PartitionKey { get; init; }

    public string RecordKind { get; init; } = Kind;

    public required string Project { get; init; }

    // The GUID of the webhook (32 digits), without the prefix of the id.
    public required string WebhookId { get; init; }

    public required StoredValue Url { get; init; }

    public ulong UrlVersion { get; init; }

    public required string UrlHost { get; init; }

    public required string UrlFingerprint { get; init; }

    public required string Endpoint { get; init; }

    public string? Description { get; init; }

    public IReadOnlyList<string> Views { get; init; } = [];

    public IReadOnlyList<string> Types { get; init; } = [];

    public bool IncludeActor { get; init; }

    public bool Enabled { get; init; }

    public string? DisabledReason { get; init; }

    public int FailedDeliveries { get; init; }

    public WebhookFailure? LastFailure { get; init; }

    public ulong Generation { get; init; }

    public DateTimeOffset? PausedUntil { get; init; }

    public required StoredValue Secret { get; init; }

    public ulong SecretVersion { get; init; }

    public WebhookPreviousSecret? PreviousSecret { get; init; }

    public KeyValueProtection Protection { get; init; }

    public required AuditStamp Created { get; init; }

    public required AuditStamp Modified { get; init; }

    // Read only: set by Cosmos DB, left out of a write (null).
    [JsonProperty("_etag")]
    [JsonPropertyName("_etag")]
    public string? ETag { get; init; }

    public static string GetId(string webhookId) => $"{IdPrefix}{webhookId}";
}
