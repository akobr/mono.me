using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Polls the queues of the crumbs in an application of one process. All services have started when it begins, and none has
/// stopped when it ends, so the crumbs can run all the time, whatever the order of the registrations is.
/// </summary>
internal sealed class MessageEventsService(
    IEventRegistry registry,
    ICrumbHostState hostState,
    IServiceProvider services,
    EventSources sources,
    IOptionsMonitor<MessagePoolingSettings> settings,
    TimeProvider time,
    ILogger<MessageEventsService> logger) : IHostedLifecycleService
{
    private MessagePollings? _pollings;

    /// <summary>Fails, and so stops the start of the application, only for what is wrong in the application.</summary>
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        var queues = registry.GetMessageReceivers().ToArray();

        if (queues.Length == 0)
        {
            return Task.CompletedTask;
        }

        var client = services.GetService<QueueServiceClient>()
            ?? throw new InvalidOperationException(
                $"The crumb '{queues[0].First().CrumbKey}' listens to the queue '{queues[0].Key}', but the application has no QueueServiceClient in its services. Add one for the storage account of the queue.");

        var progress = new MessageProgressInMemory(settings.CurrentValue.VisibilityTimeout, time);
        _pollings = new MessagePollings(client, progress, services, responseTimeout: null, hostState, settings, time, logger, sources.Stopping);
        _pollings.Create(queues);
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (_pollings is not null)
        {
            _pollings.Start();
            sources.Add(_pollings.Running);
        }

        return Task.CompletedTask;
    }

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        // the host comes to the events that were registered before these ones only when all messages have ended
        await sources.BeginStopAsync();

        if (_pollings is not null)
        {
            await _pollings.Stop(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
