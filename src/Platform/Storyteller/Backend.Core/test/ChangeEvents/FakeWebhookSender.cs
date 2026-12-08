using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Keeps every request; answers the queued results in order, then delivered.
internal sealed class FakeWebhookSender : IWebhookSender
{
    public List<WebhookRequest> Requests { get; } = [];

    public Queue<ChangeEventSendResult> Results { get; } = new();

    // Answers every request with this result while it is set.
    public ChangeEventSendResult? Always { get; set; }

    public Task<ChangeEventSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(Always ?? (Results.TryDequeue(out var result) ? result : ChangeEventSendResult.Delivered(200)));
    }
}
