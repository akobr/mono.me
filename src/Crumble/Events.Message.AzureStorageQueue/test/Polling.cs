using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>The polling of the queue <c>orders</c> on one host, with everything around it in the memory.</summary>
internal sealed class Polling
{
    public static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private readonly List<EventModel<MessageEventAttribute, MessageModel>> _receivers = [];
    private readonly Dictionary<string, RecordedProgress> _progress = [];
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

    public FakeTimeProvider Clock { get; } = new();

    /// <summary>Gets the state of a host of one process, or null on Orleans, which has the <see cref="ResponseTimeout"/> instead.</summary>
    public HostState? Host { get; init; }

    public RecordingLogger<MessageQueuePolling> Log { get; } = new();

    /// <summary>Adds a crumb that listens to the queue.</summary>
    public Polling With(string crumbKey, Func<MessageModel, Task>? run = null)
    {
        _receivers.Add(new EventModel<MessageEventAttribute, MessageModel>
        {
            CrumbKey = crumbKey,
            Event = new MessageEventAttribute { QueueKey = "orders" },
            Executor = (services, message) =>
            {
                ScopedServices.Add(services.GetRequiredService<ScopedService>());
                Runs.Add($"{crumbKey}:{message.MessageText}");
                return run?.Invoke(message) ?? Task.CompletedTask;
            },
        });
        return this;
    }

    public RecordedProgress ProgressOf(string messageId)
    {
        if (!_progress.TryGetValue(messageId, out var progress))
        {
            _progress[messageId] = progress = new RecordedProgress();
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

    /// <summary>Waits for the end of <paramref name="run"/>, while a second of the polling is only a moment of the test.</summary>
    public async Task WaitForEnd(Task run)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(10));

        while (!run.IsCompleted)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(10), patience.Token);
        }

        await run;
    }

    private MessageQueuePolling Create()
    {
        var settings = new Mock<IOptionsMonitor<MessagePoolingSettings>>();
        settings
            .SetupGet(static monitor => monitor.CurrentValue)
            .Returns(() => SettingsFailure is null ? Settings : throw SettingsFailure);
        var client = Mock.Of<QueueServiceClient>(client =>
            client.GetQueueClient("orders") == Queue && client.GetQueueClient("orders-poison") == PoisonQueue);
        var services = new ServiceCollection().AddScoped<ScopedService>().BuildServiceProvider(validateScopes: true);
        var processor = new MessageProcessor("orders", client, [.. _receivers], new Progress(this), services, Host is null ? ResponseTimeout : null, Clock, Log);

        return new MessageQueuePolling("orders", client, processor, Host, settings.Object, Clock, Log);
    }

    private sealed class Progress(Polling polling) : IMessageProgress
    {
        public Task<string[]?> GetCrumbsLeft(string key) => Find(key).GetCrumbsLeft();

        public Task SaveCrumbsLeft(string key, string[] crumbKeys) => Find(key).SaveCrumbsLeft(crumbKeys);

        public Task Clear(string key) => Find(key).Clear();

        private RecordedProgress Find(string key) => polling.ProgressOf(key["orders:".Length..]);
    }
}
