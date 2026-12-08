using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The deliveries of the change events to webhooks and Event Grid (spec 424-49, sections 8.4 and 9): each message of the
// delivery queue runs the deliverer once. A failure of the receiver is handled inside (a retry message later, a failed
// delivery, a disabled webhook); a failure of the platform throws, so the queue retries the message (host.json:
// maxDequeueCount) and then poisons it, and the poison function sends it once more an hour later. Neither counts against
// a webhook. A mapped exception is rethrown wrapped, because the exception middleware completes a non-HTTP invocation that
// failed with one.
public class ChangeEventDeliveryFunctions
{
    private readonly ChangeEventDeliverer _deliverer;
    private readonly IChangeEventDeliveryQueue _queue;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly ILogger<ChangeEventDeliveryFunctions> _logger;

    public ChangeEventDeliveryFunctions(
        ChangeEventDeliverer deliverer,
        IChangeEventDeliveryQueue queue,
        IOptions<ChangeEventsOptions> options,
        ILogger<ChangeEventDeliveryFunctions> logger)
    {
        _deliverer = deliverer;
        _queue = queue;
        _options = options;
        _logger = logger;
    }

    [Function(nameof(DeliverChangeEvents))]
    public async Task DeliverChangeEvents(
        [QueueTrigger(ChangeEventNames.DeliveryQueue)] string message,
        CancellationToken cancellationToken)
    {
        if (!ChangeEventDeliveryMessage.TryParse(message, out var delivery))
        {
            // a retry cannot make it valid, so it is dropped instead of ending in the poison queue
            _logger.LogError("A message of the change event deliveries is not valid and was dropped: {Message}", message);
            return;
        }

        if (!_options.Value.Enabled)
        {
            _logger.LogWarning("The delivery {Delivery} was dropped: ChangeEvents:Enabled is false.", delivery);
            return;
        }

        try
        {
            var outcome = await _deliverer.DeliverAsync(delivery, cancellationToken);
            _logger.LogDebug("The delivery {Delivery} ended {Outcome}.", delivery, outcome);
        }
        catch (StorytellerException exception)
        {
            throw new ChangeEventProcessingException($"The delivery {delivery} failed: {exception.Message}", exception);
        }
    }

    // The runtime moves a message here after its last failed try: a failure of the platform (Cosmos DB, the vault, the
    // queue), never of the receiver. It is sent once more after ChangeEventDeliveryMessage.RecoveryDelay, marked Recovered;
    // a recovered message poisoned again is dropped, and a later signal resumes from the cursor while the log keeps the
    // events.
    [Function(nameof(RecoverChangeEventDeliveries))]
    public async Task RecoverChangeEventDeliveries(
        [QueueTrigger(ChangeEventNames.DeliveryPoisonQueue)] string message,
        CancellationToken cancellationToken)
    {
        if (!ChangeEventDeliveryMessage.TryParse(message, out var delivery))
        {
            _logger.LogError("A poisoned message of the change event deliveries is not valid and was dropped: {Message}", message);
            return;
        }

        if (delivery.Recovered)
        {
            _logger.LogError(
                "The delivery {Delivery} failed again after its recovery and was dropped; a later signal of the view resumes from its cursor. The message: {Message}",
                delivery,
                message);
            return;
        }

        if (!_options.Value.Enabled)
        {
            _logger.LogWarning("The poisoned delivery {Delivery} was dropped: ChangeEvents:Enabled is false.", delivery);
            return;
        }

        await _queue.SendAsync(delivery with { Recovered = true, Behind = 0 }, ChangeEventDeliveryMessage.RecoveryDelay, cancellationToken);
        _logger.LogWarning(
            "The delivery {Delivery} kept failing on the platform's side; it is tried once more in {Delay}.",
            delivery,
            ChangeEventDeliveryMessage.RecoveryDelay);
    }
}
