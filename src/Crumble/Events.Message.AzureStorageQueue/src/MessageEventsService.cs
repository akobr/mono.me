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
    IHostApplicationLifetime lifetime,
    IOptionsMonitor<MessagePoolingSettings> settings,
    TimeProvider time,
    ILogger<MessageEventsService> logger) : IHostedLifecycleService, IDisposable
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
        _pollings = new MessagePollings(client, progress, services, responseTimeout: null, hostState, settings, time, logger);
        _pollings.Create(queues);
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        _pollings?.Start();
        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        if (_pollings is null)
        {
            return Task.CompletedTask;
        }

        // The host comes to the services that were registered before this one only when all messages have ended. The signal
        // reaches the other events now, so that they take nothing more. Without it a direct stop of the host gives it later.
        lifetime.StopApplication();
        return _pollings.Stop(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Ends the polling of an application that is disposed without a stop, for example because the start of another service has
    /// failed. Otherwise it would go on until the process ends, and take messages whose crumbs cannot run without the services.
    /// </summary>
    public void Dispose() => _pollings?.Cancel();
}
