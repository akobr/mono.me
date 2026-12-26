using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Orleans;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>The polling of the queue <c>orders</c> on one silo, with everything around it in the memory.</summary>
internal sealed class Polling
{
    public static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private readonly List<ActionModel<MessageActionAttribute, MessageModel>> _receivers = [];
    private readonly Dictionary<string, ProgressInMemory> _progress = [];
    private MessageQueuePolling? _polling;

    public Polling()
    {
        Queue = new QueueInMemory("orders", Events);
        PoisonQueue = new QueueInMemory("orders-poison", Events);
    }

    /// <summary>Gets what happened to the messages of both queues, in its order.</summary>
    public List<string> Events { get; } = [];

    public QueueInMemory Queue { get; }

    public QueueInMemory PoisonQueue { get; }

    /// <summary>Gets the runs of the crumbs, as <c>crumb:text</c>.</summary>
    public List<string> Runs { get; } = [];

    /// <summary>Gets the scoped service that each run got.</summary>
    public List<ScopedService> ScopedServices { get; } = [];

    public MessagePoolingSettings Settings { get; } = new() { BatchSize = 4, MaxDequeueCount = 3 };

    /// <summary>Gets or sets what reading the settings throws, as the options do when a changed value is not valid.</summary>
    public Exception? SettingsFailure { get; set; }

    public RecordingLogger<MessageQueuePolling> Log { get; } = new();

    /// <summary>Adds a crumb that listens to the queue.</summary>
    public Polling With(string crumbKey, Func<MessageModel, Task>? run = null)
    {
        _receivers.Add(new ActionModel<MessageActionAttribute, MessageModel>
        {
            CrumbKey = crumbKey,
            Action = new MessageActionAttribute { QueueKey = "orders" },
            Executor = (services, message) =>
            {
                ScopedServices.Add(services.GetRequiredService<ScopedService>());
                Runs.Add($"{crumbKey}:{message.MessageText}");
                return run?.Invoke(message) ?? Task.CompletedTask;
            },
        });
        return this;
    }

    public ProgressInMemory ProgressOf(string messageId)
    {
        if (!_progress.TryGetValue(messageId, out var progress))
        {
            _progress[messageId] = progress = new ProgressInMemory();
        }

        return progress;
    }

    /// <summary>Polls once, and gives back the pause until the next poll.</summary>
    public Task<TimeSpan> Poll() => (_polling ??= Create()).Poll();

    /// <summary>One poll after the visibility timeout of all messages.</summary>
    public Task<TimeSpan> PollAgain()
    {
        Queue.ShowAgain();
        return Poll();
    }

    public Task Run(CancellationToken stop) => (_polling ??= Create()).Run(stop);

    private MessageQueuePolling Create()
    {
        var grains = new Mock<IGrainFactory>();
        grains
            .Setup(static factory => factory.GetGrain<IMessageProgressGrain>(It.IsAny<string>(), null))
            .Returns((string key, string _) => ProgressOf(key["orders:".Length..]));
        var settings = new Mock<IOptionsMonitor<MessagePoolingSettings>>();
        settings
            .SetupGet(static monitor => monitor.CurrentValue)
            .Returns(() => SettingsFailure is null ? Settings : throw SettingsFailure);
        var client = Mock.Of<QueueServiceClient>(client =>
            client.GetQueueClient("orders") == Queue && client.GetQueueClient("orders-poison") == PoisonQueue);
        var services = new ServiceCollection().AddScoped<ScopedService>().BuildServiceProvider(validateScopes: true);
        var processor = new MessageProcessor("orders", client, [.. _receivers], grains.Object, services, ResponseTimeout, Log);

        return new MessageQueuePolling("orders", client, processor, settings.Object, Log);
    }
}
