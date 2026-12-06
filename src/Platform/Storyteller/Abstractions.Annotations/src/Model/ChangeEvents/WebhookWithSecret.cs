using System.Diagnostics.CodeAnalysis;

namespace _42.Platform.Storyteller;

// A webhook with its signing secret, which the API answers once: to the create and to a rotation, never cached.
public record class WebhookWithSecret : Webhook
{
    public WebhookWithSecret()
    {
    }

    [SetsRequiredMembers]
    public WebhookWithSecret(Webhook webhook, string secret)
        : base(webhook)
    {
        Secret = secret;
    }

    // whsec_ and the base64 of 32 random bytes; those bytes are the key of the HMAC-SHA256 signatures (Standard Webhooks).
    public required string Secret { get; init; }
}
