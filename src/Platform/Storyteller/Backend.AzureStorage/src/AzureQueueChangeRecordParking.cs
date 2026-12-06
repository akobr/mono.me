using _42.Platform.Storyteller.ChangeEvents;
using Azure.Storage.Queues;

namespace _42.Platform.Storyteller;

// The references of parked change records as JSON messages of a storage queue (ChangeEventNames.ParkedQueue), created on
// first use; its function reads the records back and processes them. A message waits for its replay as an invisible
// message (the visibility timeout of the send), so a replay that fails is parked again later instead of being retried
// at once by the queue.
public sealed class AzureQueueChangeRecordParking : IChangeRecordParking
{
    private readonly QueueClient _queue;
    private volatile bool _isQueueReady;

    public AzureQueueChangeRecordParking(QueueClient queue)
    {
        _queue = queue;
    }

    public async Task ParkAsync(
        ChangeRecordParkedMessage message,
        TimeSpan delay,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "A message cannot be replayed before it is parked.");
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
