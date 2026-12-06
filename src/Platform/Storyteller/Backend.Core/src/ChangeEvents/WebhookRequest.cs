namespace _42.Platform.Storyteller.ChangeEvents;

// One signed POST of a page to a webhook. Not a record: its text names the message, the host and the fingerprint only,
// because the URL is often a credential itself (Slack, Teams, ?code=) and must never reach a log.
public sealed class WebhookRequest
{
    // The plain URL: send to it, never log it.
    public required string Url { get; init; }

    public required string Host { get; init; }

    public required string Fingerprint { get; init; }

    // webhook-id: stable across the retries of the page.
    public required string MessageId { get; init; }

    // webhook-timestamp: the Unix seconds of this attempt.
    public required long Timestamp { get; init; }

    // webhook-signature: "v1,…", and a second "v1,…" of the previous secret during its grace, space-separated.
    public required string Signature { get; init; }

    // The exact bytes the signatures cover: a JSON array of CloudEvents (application/cloudevents-batch+json).
    public required ReadOnlyMemory<byte> Body { get; init; }

    public override string ToString() => $"{MessageId} to {Host} ({Fingerprint})";
}
