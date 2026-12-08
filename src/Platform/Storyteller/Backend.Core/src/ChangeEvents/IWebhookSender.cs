namespace _42.Platform.Storyteller.ChangeEvents;

// Posts one signed page to a webhook's URL (spec 424-49, section 8.5): the host's HTTP client, which connects only to
// public addresses, follows no redirect and reads no answer body. A failure of the receiver is a result, never an
// exception; only a cancellation of the caller throws.
public interface IWebhookSender
{
    Task<ChangeEventSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default);
}
