using System;
using System.Collections.Generic;

namespace _42.Platform.Storyteller;

// A webhook of a project's change events as the API shows it (spec 424-49, section 8.1): its settings and its delivery
// state, never its URL, which is often a credential itself (Slack, Teams, ?code=), nor its signing secret. Endpoint names
// the host only, and Fingerprint tells two URLs apart.
public record class Webhook
{
    // A GUID in its 32-digit form.
    public required string Id { get; init; }

    // The scheme and host of the URL with the rest left out, as https://hooks.example.com/….
    public required string Endpoint { get; init; }

    // The first 16 hexadecimal characters of the SHA-256 of the URL.
    public required string Fingerprint { get; init; }

    public string? Description { get; init; }

    // The views whose events it receives; empty for every view.
    public IReadOnlyList<string> Views { get; init; } = [];

    // Kinds or short types, as the types of the watch; empty for every type.
    public IReadOnlyList<string> Types { get; init; } = [];

    // Whether its events name who made the change (never the client app the person used).
    public bool IncludeActor { get; init; }

    public bool Enabled { get; init; }

    // Why the platform disabled it (the receiver answered 410, or too many deliveries failed); null when a user did.
    public string? DisabledReason { get; init; }

    // Deliveries in a row that failed every attempt; a delivery that succeeds sets it back to 0.
    public int FailedDeliveries { get; init; }

    public WebhookFailure? LastFailure { get; init; }

    // 1 for the secret of the create, one more with each rotation.
    public ulong SecretVersion { get; init; }

    // After a rotation, until when the previous secret signs the deliveries beside the current one.
    public DateTimeOffset? PreviousSecretValidUntil { get; init; }

    // The level that protects the signing secret at rest, as the project's policy gave it at the last create or rotation;
    // the URL is protected at the level the policy gave when it was set.
    public KeyValueProtection Protection { get; init; }

    public required AuditStamp Created { get; init; }

    public required AuditStamp Modified { get; init; }
}
