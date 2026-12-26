using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Storage;

namespace _42.Crumble;

/// <summary>
/// Polls the queues of the crumbs of this silo while it is active. Azure hides a message that a silo has received from the
/// others, so the silos share the messages of a queue without knowing of each other.
/// </summary>
internal sealed class MessageActionsBootstrap(
    IActionRegistry registry,
    QueueServiceClient client,
    IGrainFactory grains,
    IServiceProvider services,
    IOptionsMonitor<MessagePoolingSettings> settings,
    IOptions<SiloMessagingOptions> messaging,
    ILogger<MessageActionsBootstrap> logger)
    : ILifecycleParticipant<ISiloLifecycle>, ILifecycleObserver
{
    private readonly CancellationTokenSource _stop = new();
    private Task _polling = Task.CompletedTask;

    /// <summary>
    /// The last stage to start and the first one to stop: a silo that stops finishes its messages while it can still
    /// activate grains.
    /// </summary>
    public void Participate(ISiloLifecycle lifecycle) =>
        lifecycle.Subscribe(nameof(MessageActionsBootstrap), ServiceLifecycleStage.Active + 1, this);

    /// <summary>Fails, and so stops the silo, only for what is wrong in this silo.</summary>
    public Task OnStart(CancellationToken cancellationToken = default)
    {
        var queues = registry.GetMessageReceivers().ToArray();

        if (queues.Length == 0)
        {
            return Task.CompletedTask;
        }

        foreach (var queue in queues)
        {
            MessageQueues.ThrowIfNotQueueName(queue.Key, queue.First().CrumbKey);
        }

        // only a message whose crumb failed needs it, and that is too late to learn that there is none
        if (services.GetService<IGrainStorage>() is null)
        {
            throw new InvalidOperationException(
                "Message actions need a default grain storage. It keeps which crumbs are left for a message when some have failed.");
        }

        var (hidden, patience) = (settings.CurrentValue.VisibilityTimeout, messaging.Value.ResponseTimeout);

        if (hidden <= patience)
        {
            logger.LogWarning(
                "A message is hidden for {VisibilityTimeout}, but its crumbs can run for {ResponseTimeout}, the response timeout of Orleans. Another silo can receive it while they run.",
                hidden,
                patience);
        }

        // here and not in the tasks: what cannot be created must stop the start, and not leave a queue without its polling
        var pollings = queues.Select(queue => Create(queue.Key, [.. queue])).ToArray();

        // an activity of the start would be the parent of all messages, as long as the silo runs
        using (ExecutionContext.SuppressFlow())
        {
            _polling = Task.WhenAll(pollings.Select(polling => Task.Run(() => polling.Run(_stop.Token), CancellationToken.None)));
        }

        return Task.CompletedTask;
    }

    /// <summary>Waits for the crumbs that run, as long as the shutdown of the silo allows.</summary>
    public async Task OnStop(CancellationToken cancellationToken = default)
    {
        await _stop.CancelAsync();
        await _polling.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (!_polling.IsCompleted)
        {
            logger.LogWarning("The silo stops before all its messages are settled. Those that are not come again.");
        }
    }

    private MessageQueuePolling Create(string queueKey, ActionModel<MessageActionAttribute, MessageModel>[] receivers)
    {
        var processor = new MessageProcessor(queueKey, client, receivers, grains, services, messaging.Value.ResponseTimeout, logger);
        return new MessageQueuePolling(queueKey, client, processor, settings, logger);
    }
}
