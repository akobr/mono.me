using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.ChangeEvents;

// A webhook as it is stored (spec 424-49, section 8.1): its settings, its URL and signing secret protected like a
// key/value secret (WebhookService), and the state of its deliveries. Written only with the ETag of the read it came
// from, so a delivery and a user never overwrite each other's change.
public sealed record class WebhookEndpoint
{
    public required string Organization { get; init; }

    public required string Project { get; init; }

    // A GUID in its 32-digit form.
    public required string Id { get; init; }

    // The URL, protected at the level of its own StoredValue.Protection under the identity WebhookService.UrlIdentity.
    public required StoredValue Url { get; init; }

    // The version of the URL's protection identity: 1, one more with each new URL.
    public ulong UrlVersion { get; init; } = 1;

    // The host of the URL, which logs may name.
    public required string UrlHost { get; init; }

    // The first 16 hexadecimal characters of the SHA-256 of the URL.
    public required string UrlFingerprint { get; init; }

    // What the API shows of the URL: https://{host}/….
    public required string Endpoint { get; init; }

    public string? Description { get; init; }

    // Empty for every view.
    public IReadOnlyList<string> Views { get; init; } = [];

    // Kinds or short types; empty for every type.
    public IReadOnlyList<string> Types { get; init; } = [];

    public bool IncludeActor { get; init; }

    public bool Enabled { get; init; } = true;

    public string? DisabledReason { get; init; }

    public int FailedDeliveries { get; init; }

    public WebhookFailure? LastFailure { get; init; }

    // One more each time the webhook is enabled again or gets a new URL: the receiver is fixed or another one, so the pages
    // that failed before are tried again at once, with their attempts counted from the start (ChangeEventCursor).
    public ulong Generation { get; init; }

    // Until when the deliveries of every view do not connect: the receiver did not answer one in time, and each further
    // try would hold a worker of the shared delivery queue for the whole timeout. They count as failed attempts instead.
    public DateTimeOffset? PausedUntil { get; init; }

    // whsec_…, protected under the identity WebhookService.SecretIdentity of SecretVersion.
    public required StoredValue Secret { get; init; }

    public ulong SecretVersion { get; init; } = 1;

    // The secret before the last rotation, which signs beside the current one until its ValidUntil.
    public WebhookPreviousSecret? PreviousSecret { get; init; }

    // The level of the current secret.
    public KeyValueProtection Protection { get; init; }

    public required AuditStamp Created { get; init; }

    public required AuditStamp Modified { get; init; }

    // The ETag of the read; null for an endpoint not stored yet.
    public string? ETag { get; init; }

    // Whether the endpoint takes the events of the view.
    public bool Covers(string view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Views.Count == 0 || Views.Contains(view, StringComparer.Ordinal);
    }

    // The filter of its Types; null for every type. Types are checked when they are stored, so they always parse.
    public ChangeEventTypeFilter? GetTypeFilter()
    {
        return ChangeEventTypeFilter.TryParse(Types, out var filter, out _) ? filter : ChangeEventTypeFilter.ForKinds([]);
    }
}
