using _42.Platform.Storyteller.ChangeEvents;
using Azure.Storage.Queues;

namespace _42.Platform.Storyteller;

// The messages of the deliveries to webhooks and Event Grid as JSON messages of a storage queue
// (ChangeEventNames.DeliveryQueue), created on first use; its function runs them. A retry or a re-send waits as an
// invisible message (the visibility timeout of the send), so the schedule of the retries is the queue's, not a timer's.
public sealed class AzureQueueChangeEventDeliveryQueue : IChangeEventDeliveryQueue
{
    // The longest visibility timeout a storage queue takes.
    public static readonly TimeSpan MaxDelay = TimeSpan.FromDays(7);

    private readonly QueueClient _queue;
    private volatile bool _isQueueReady;

    public AzureQueueChangeEventDeliveryQueue(QueueClient queue)
    {
        _queue = queue;
    }

    public async Task SendAsync(ChangeEventDeliveryMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (delay < TimeSpan.Zero || delay > MaxDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "A delivery waits between zero and seven days.");
        }

        if (!_isQueueReady)
        {
            await _queue.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            _isQueueReady = true;
        }

        await _queue.SendMessageAsync(
            message.ToJson(),
            visibilityTimeout: delay > TimeSpan.Zero ? delay : null,
            cancellationToken: cancellationToken);
    }
}
