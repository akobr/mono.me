using System.Collections.Concurrent;
using System.Diagnostics;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Orleans;
using Orleans.Configuration;
using Orleans.Runtime;
using Orleans.Storage;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>What <c>AddMessageActions()</c> starts with a silo, and what keeps the silo from starting.</summary>
public class MessageActionsStartTests
{
    private readonly ConcurrentQueue<string> _polls = new();
    private readonly ConcurrentQueue<Activity?> _activities = new();
    private readonly RecordingLogger<MessageActionsBootstrap> _log = new();
    private readonly List<ActionModel<MessageActionAttribute, MessageModel>> _actions = [];
    private readonly IServiceCollection _services = new ServiceCollection();

    public MessageActionsStartTests()
    {
        var client = new Mock<QueueServiceClient>();
        client
            .Setup(static service => service.GetQueueClient(It.IsAny<string>()))
            .Returns((string name) =>
            {
                var queue = new Mock<QueueClient>();
                queue
                    .Setup(static it => it.ReceiveMessagesAsync(It.IsAny<int?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
                    .Callback(() =>
                    {
                        _activities.Enqueue(Activity.Current);
                        _polls.Enqueue(name);
                    })
                    .ThrowsAsync(QueueInMemory.NotFound);
                return queue.Object;
            });
        _services
            .AddOptions()
            .AddSingleton(client.Object)
            .AddSingleton(Mock.Of<IGrainFactory>())
            .AddSingleton(Mock.Of<IGrainStorage>())
            .AddSingleton<ILogger<MessageActionsBootstrap>>(_log)
            .AddSingleton(Mock.Of<IActionRegistry>(registry => registry.GetActions<MessageActionAttribute, MessageModel>() == _actions));
    }

    [Fact]
    public async Task Each_queue_with_a_crumb_is_polled_until_the_silo_stops()
    {
        Listen("orders", "invoices", null, "orders", "messages");

        var bootstrap = await Start(static settings => settings.PoolingMinInterval = settings.PoolingMaxInterval = TimeSpan.FromHours(1));
        await WaitForPolls(3);
        await bootstrap.OnStop(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // "messages" is the queue of an action that names none
        _polls.ShouldBe(["orders", "invoices", "messages"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_activity_of_the_start_is_not_the_one_of_the_messages()
    {
        // all messages would be in one trace, as long as the silo runs
        using var activity = new Activity("start of the application").Start();
        Listen("orders");

        var bootstrap = await Start();
        await WaitForPolls(1);
        await bootstrap.OnStop(CancellationToken.None);

        _activities.ShouldAllBe(static current => current == null);
        Activity.Current.ShouldBe(activity);
    }

    [Fact]
    public async Task The_polling_starts_after_the_silo_and_stops_before_it()
    {
        var lifecycle = new Mock<ISiloLifecycle>();
        AddMessageActions();
        await using var provider = _services.BuildServiceProvider();

        // added twice, it still polls once
        var participant = provider.GetServices<ILifecycleParticipant<ISiloLifecycle>>().ShouldHaveSingleItem();
        participant.Participate(lifecycle.Object);

        // the silo can activate no grain any more once the stage before Active stops
        lifecycle.Verify(
            it => it.Subscribe(It.IsAny<string>(), It.Is<int>(static stage => stage > ServiceLifecycleStage.Active), (ILifecycleObserver)participant),
            Times.Once);

        void AddMessageActions() => _services.AddMessageActions().AddMessageActions();
    }

    [Fact]
    public async Task A_stop_does_not_wait_longer_than_the_silo_allows()
    {
        var never = new TaskCompletionSource<Azure.Response<QueueMessage[]>>();
        var started = new TaskCompletionSource();
        var queue = new Mock<QueueClient>();
        queue
            .Setup(static it => it.ReceiveMessagesAsync(It.IsAny<int?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Callback(started.SetResult)
            .Returns(never.Task);
        _services.AddSingleton(Mock.Of<QueueServiceClient>(client => client.GetQueueClient(It.IsAny<string>()) == queue.Object));
        Listen("orders");
        var bootstrap = await Start();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await bootstrap.OnStop(new CancellationToken(canceled: true)).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        _log.Warnings.ShouldHaveSingleItem().ShouldContain("The silo stops before");
    }

    [Fact]
    public async Task A_silo_without_a_message_action_needs_no_grain_storage()
    {
        _services.AddSingleton<IGrainStorage>(static _ => null!);

        var bootstrap = await Start();
        await bootstrap.OnStop(CancellationToken.None);

        _polls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_silo_without_a_grain_storage_does_not_start()
    {
        // a message would need it only after a failure, and would then come again until it expires
        _services.AddSingleton<IGrainStorage>(static _ => null!);
        Listen("orders");

        (await Should.ThrowAsync<InvalidOperationException>(() => Start())).Message.ShouldStartWith("Message actions need a default grain storage.");

        _polls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_silo_does_not_start_when_the_polling_of_a_queue_cannot_be_created()
    {
        // for example settings that a reload has made invalid in just this moment
        _services.AddSingleton(Mock.Of<QueueServiceClient>(MockBehavior.Strict));
        Listen("orders");

        await Should.ThrowAsync<MockException>(() => Start());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0-1-2")]
    [InlineData("a2345678901234567890123456789012345678901234567890123456")]
    public async Task A_name_that_Azure_allows_is_polled(string queueKey)
    {
        Listen(queueKey);

        var bootstrap = await Start();
        await WaitForPolls(1);
        await bootstrap.OnStop(CancellationToken.None);

        _polls.Distinct().ShouldBe([queueKey]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("MyQueue")]
    [InlineData("my_queue")]
    [InlineData("-orders")]
    [InlineData("orders-")]
    [InlineData("my--orders")]
    [InlineData("orders\n")]
    [InlineData("a23456789012345678901234567890123456789012345678901234567")]
    public async Task A_name_that_Azure_does_not_allow_stops_the_silo_before_any_polling(string queueKey)
    {
        Listen("orders", queueKey);

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => Start());

        failure.Message.ShouldStartWith($"The crumb 'crumb of {queueKey}' listens to the queue '{queueKey}', which cannot be the name");
        _polls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(31, 0)]
    public async Task There_is_a_warning_when_crumbs_can_run_longer_than_their_message_is_hidden(int hiddenSeconds, int warnings)
    {
        _services.Configure<SiloMessagingOptions>(static options => options.ResponseTimeout = TimeSpan.FromSeconds(30));
        Listen("orders");

        var bootstrap = await Start(settings => settings.VisibilityTimeout = TimeSpan.FromSeconds(hiddenSeconds));
        await bootstrap.OnStop(CancellationToken.None);

        _log.Warnings.Count(static text => text.Contains("the response timeout of Orleans", StringComparison.Ordinal)).ShouldBe(warnings);
    }

    [Fact]
    public void The_default_settings_are_valid()
    {
        var settings = ReadSettings(null);

        settings.PoolingMaxInterval.ShouldBe(TimeSpan.FromMinutes(1));
        settings.BatchSize.ShouldBe(Math.Min(Environment.ProcessorCount, 32));
    }

    [Theory]
    [InlineData(nameof(MessagePoolingSettings.PoolingMinInterval), 0)]
    [InlineData(nameof(MessagePoolingSettings.PoolingMaxInterval), 0.01)]
    [InlineData(nameof(MessagePoolingSettings.PoolingMaxInterval), 86401)]
    [InlineData(nameof(MessagePoolingSettings.BatchSize), 0)]
    [InlineData(nameof(MessagePoolingSettings.BatchSize), 33)]
    [InlineData(nameof(MessagePoolingSettings.VisibilityTimeout), 0.5)]
    [InlineData(nameof(MessagePoolingSettings.VisibilityTimeout), 604801)]
    [InlineData(nameof(MessagePoolingSettings.MaxDequeueCount), 0)]
    public void Settings_that_cannot_work_are_refused(string setting, double value)
    {
        var property = typeof(MessagePoolingSettings).GetProperty(setting)!;
        object typed = property.PropertyType == typeof(int) ? (int)value : TimeSpan.FromSeconds(value);

        Should.Throw<OptionsValidationException>(() => ReadSettings(settings => property.SetValue(settings, typed)))
            .Failures.ShouldHaveSingleItem().ShouldStartWith(setting);
    }

    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(32, 604800, 1, 86400)]
    public void Settings_at_their_limits_are_valid(int batchSize, int visibilitySeconds, int minSeconds, int maxSeconds)
    {
        Should.NotThrow(() => ReadSettings(settings =>
        {
            settings.BatchSize = batchSize;
            settings.VisibilityTimeout = TimeSpan.FromSeconds(visibilitySeconds);
            settings.PoolingMinInterval = TimeSpan.FromSeconds(minSeconds);
            settings.PoolingMaxInterval = TimeSpan.FromSeconds(maxSeconds);
            settings.MaxDequeueCount = 1;
        }));
    }

    private static MessagePoolingSettings ReadSettings(Action<MessagePoolingSettings>? configure)
    {
        using var provider = new ServiceCollection().AddMessageActions(configure).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MessagePoolingSettings>>().Value;
    }

    private void Listen(params string?[] queueKeys) => _actions.AddRange(
        queueKeys.Select(static queueKey => new ActionModel<MessageActionAttribute, MessageModel>
        {
            CrumbKey = $"crumb of {queueKey}",
            Action = new MessageActionAttribute { QueueKey = queueKey },
            Executor = static (_, _) => Task.CompletedTask,
        }));

    private async Task<ILifecycleObserver> Start(Action<MessagePoolingSettings>? configure = null)
    {
        var provider = _services.AddMessageActions(configure).BuildServiceProvider();
        var bootstrap = (ILifecycleObserver)provider.GetRequiredService<ILifecycleParticipant<ISiloLifecycle>>();
        await bootstrap.OnStart(CancellationToken.None);
        return bootstrap;
    }

    private async Task WaitForPolls(int count)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(10));

        while (_polls.Count < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), patience.Token);
        }
    }
}
