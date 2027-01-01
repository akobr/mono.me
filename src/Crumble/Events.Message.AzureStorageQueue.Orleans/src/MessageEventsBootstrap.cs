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
internal sealed class MessageEventsBootstrap(
    IEventRegistry registry,
    QueueServiceClient client,
    IGrainFactory grains,
    IServiceProvider services,
    IOptionsMonitor<MessagePoolingSettings> settings,
    IOptions<SiloMessagingOptions> messaging,
    TimeProvider time,
    ILogger<MessageEventsBootstrap> logger)
    : ILifecycleParticipant<ISiloLifecycle>, ILifecycleObserver
{
    private MessagePollings? _pollings;

    /// <summary>
    /// The last stage to start and the first one to stop: a silo that stops finishes its messages while it can still
    /// activate grains.
    /// </summary>
    public void Participate(ISiloLifecycle lifecycle) =>
        lifecycle.Subscribe(nameof(MessageEventsBootstrap), ServiceLifecycleStage.Active + 1, this);

    /// <summary>Fails, and so stops the silo, only for what is wrong in this silo.</summary>
    public Task OnStart(CancellationToken cancellationToken = default)
    {
        var queues = registry.GetMessageReceivers().ToArray();

        if (queues.Length == 0)
        {
            return Task.CompletedTask;
        }

        var patience = messaging.Value.ResponseTimeout;
        _pollings = new MessagePollings(client, new MessageProgressGrains(grains), services, patience, hostState: null, settings, time, logger);
        _pollings.Create(queues);

        // only a message whose crumb failed needs it, and that is too late to learn that there is none
        if (services.GetService<IGrainStorage>() is null)
        {
            throw new InvalidOperationException(
                "Message events need a default grain storage. It keeps which crumbs are left for a message when some have failed.");
        }

        var hidden = settings.CurrentValue.VisibilityTimeout;

        if (hidden <= patience)
        {
            logger.LogWarning(
                "A message is hidden for {VisibilityTimeout}, but its crumbs can run for {ResponseTimeout}, the response timeout of Orleans. Another silo can receive it while they run.",
                hidden,
                patience);
        }

        _pollings.Start();
        return Task.CompletedTask;
    }

    /// <summary>Waits for the crumbs that run, as long as the shutdown of the silo allows.</summary>
    public Task OnStop(CancellationToken cancellationToken = default) => _pollings?.Stop(cancellationToken) ?? Task.CompletedTask;
}
