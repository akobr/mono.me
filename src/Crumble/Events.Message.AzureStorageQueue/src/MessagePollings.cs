using Azure.Storage.Queues;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// The pollings of one host, one for each queue that its crumbs listen to. The host starts them as its last step, when it can
/// run crumbs, and stops them as its first one.
/// </summary>
/// <remarks>
/// A silo of Orleans has a response timeout, and no state: it takes calls as long as it polls. A host of one process has a
/// state, no timeout, and a signal that stops all its events.
/// </remarks>
internal sealed class MessagePollings(
    QueueServiceClient client,
    IMessageProgress progress,
    IServiceProvider services,
    TimeSpan? responseTimeout,
    ICrumbHostState? hostState,
    IOptionsMonitor<MessagePoolingSettings> settings,
    TimeProvider time,
    ILogger logger,
    CancellationToken stopping = default)
{
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    private MessageQueuePolling[] _pollings = [];

    /// <summary>Ends after the stop, when all messages are settled that were received.</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Creates the pollings. What fails here is wrong in the application: it must stop the start of the host, and not leave a
    /// queue without its polling.
    /// </summary>
    /// <exception cref="InvalidOperationException">A crumb listens to a queue whose name Azure does not allow.</exception>
    public void Create(IReadOnlyCollection<IGrouping<string, EventModel<MessageEventAttribute, MessageModel>>> queues)
    {
        foreach (var queue in queues)
        {
            MessageQueues.ThrowIfNotQueueName(queue.Key, queue.First().CrumbKey);
        }

        _pollings = [.. queues.Select(queue => Create(queue.Key, [.. queue]))];
    }

    public void Start()
    {
        // an activity of the start would be the parent of all messages, as long as the host runs
        using (ExecutionContext.SuppressFlow())
        {
            Running = Task.WhenAll(_pollings.Select(polling => Task.Run(() => polling.Run(_stop.Token), CancellationToken.None)));
        }
    }

    /// <summary>Receives nothing more, and waits for the crumbs that run, as long as the shutdown of the host allows.</summary>
    public async Task Stop(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        await Running.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (!Running.IsCompleted)
        {
            logger.LogWarning("The host stops before all its messages are settled. Those that are not come again.");
        }
    }

    private MessageQueuePolling Create(string queueKey, EventModel<MessageEventAttribute, MessageModel>[] receivers)
    {
        var processor = new MessageProcessor(queueKey, client, receivers, progress, services, responseTimeout, time, logger);
        return new MessageQueuePolling(queueKey, client, processor, hostState, settings, time, logger);
    }
}
