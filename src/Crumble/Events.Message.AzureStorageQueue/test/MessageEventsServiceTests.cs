using System.Diagnostics;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>The message events of an application of one process: what its start refuses, when it polls, and how it stops.</summary>
public sealed class MessageEventsServiceTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly AsyncLocal<string?> Flowing = new();

    private readonly List<string> _events = [];
    private readonly QueueInMemory _orders;
    private readonly HostState _state = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly RecordingLogger<MessageEventsService> _log = new();
    private readonly HostApplicationBuilder _builder = Host.CreateEmptyApplicationBuilder(null);
    private IHost? _host;

    public MessageEventsServiceTests()
    {
        _orders = new QueueInMemory("orders", _events);
        var poison = new QueueInMemory("orders-poison", _events);
        _builder.Services
            .AddCrumbleCore()
            .AddSingleton<ICrumbHostState>(_state)
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton<ILogger<MessageEventsService>>(_log)
            .AddSingleton(Mock.Of<QueueServiceClient>(client =>
                client.GetQueueClient("orders") == _orders && client.GetQueueClient("orders-poison") == poison));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _host?.Dispose();

    [Fact]
    public async Task The_stop_waits_for_the_messages_that_were_received_and_nothing_else_is_received()
    {
        var (started, end) = (CreateSignal(), CreateSignal());
        Listen("orders", _ =>
        {
            started.SetResult();
            return end.Task;
        });
        _orders.Put("text");
        var late = AddLateService();
        var host = await StartAsync();
        await started.Task.WaitAsync(Patience, Cancellation);
        _orders.Put("too late");

        var stop = host.StopAsync(Cancellation);
        (await Task.WhenAny(stop, Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation))).ShouldNotBe(stop);

        // a crumb can need any service until it has ended, but the other events must not start new ones
        late.IsStopped.ShouldBeFalse();
        host.Services.GetRequiredService<EventSources>().Stopping.IsCancellationRequested.ShouldBeTrue();
        end.SetResult();
        await stop.WaitAsync(Patience, Cancellation);

        _events.ShouldBe(["orders-1 deleted"]);
        _orders.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("too late");
        _orders.Polls.ShouldHaveSingleItem();
        _log.Entries.ShouldBeEmpty();
    }

    /// <summary>The host stops one service after the other, and another one can come first and take its time.</summary>
    [Fact]
    public async Task After_the_signal_of_the_stop_nothing_is_received()
    {
        Listen("orders");
        var host = await StartAsync();
        await WaitWhileTimePasses(() => !_orders.Polls.IsEmpty);

        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        await PutAndLetTimePassAsync("too late");

        _orders.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("too late");
        await host.StopAsync(Cancellation);
        _events.ShouldBeEmpty();
    }

    /// <summary>It can wait for long, for example until a load balancer sends nothing more.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Code_that_listens_to_the_stop_of_the_application_does_not_keep_the_polling_alive(bool beginsWithTheSignal)
    {
        Listen("orders");
        using var allKnow = new ManualResetEventSlim();

        // who registers first gets the signal last, so the polling has it then
        var host = await StartAsync(prepare: host => host.Services.GetRequiredService<EventSources>().Stopping.Register(allKnow.Set));
        await WaitWhileTimePasses(() => !_orders.Polls.IsEmpty);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Register(() =>
        {
            allKnow.Wait(Patience / 2);
            PutAndLetTimePassAsync("too late").GetAwaiter().GetResult();
        });

        var signal = beginsWithTheSignal ? Task.Run(lifetime.StopApplication, Cancellation) : Task.CompletedTask;
        await host.StopAsync(Cancellation).WaitAsync(Patience, Cancellation);
        await signal;

        _events.ShouldBeEmpty();
        _orders.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("too late");
    }

    [Fact]
    public async Task The_stop_waits_only_as_long_as_the_shutdown_allows()
    {
        var started = CreateSignal();
        Listen("orders", _ =>
        {
            started.SetResult();
            return new TaskCompletionSource().Task;
        });
        _orders.Put("text");
        var host = await StartAsync();
        await started.Task.WaitAsync(Patience, Cancellation);

        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await host.StopAsync(limit.Token).WaitAsync(Patience, Cancellation);

        _log.Warnings.ShouldHaveSingleItem().ShouldContain("The host stops before all its messages are settled.");
    }

    [Fact]
    public async Task An_application_that_is_disposed_without_a_stop_receives_nothing_more()
    {
        Listen("orders");
        var host = await StartAsync(static settings => settings.PoolingMinInterval = settings.PoolingMaxInterval = TimeSpan.FromHours(1));
        await WaitWhileTimePasses(() => !_orders.Polls.IsEmpty);

        host.Dispose();
        _orders.Put("text");
        _clock.Advance(TimeSpan.FromHours(2));
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);

        // its crumb could not run without the services, and the message would lose a delivery
        _orders.Polls.ShouldHaveSingleItem();
        _log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_polling_begins_when_all_services_have_started()
    {
        Listen("orders");
        var late = AddLateService();

        var host = await StartAsync();
        await WaitWhileTimePasses(() => !_orders.Polls.IsEmpty);
        await host.StopAsync(Cancellation);

        late.PollsAtStart.ShouldBe(0);

        // added twice, it still polls once
        host.Services.GetServices<IHostedService>().OfType<MessageEventsService>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Nothing_flows_from_the_start_of_the_application_into_its_messages()
    {
        // all messages would be in one trace, as long as the application runs
        using var activity = new Activity("start of the application").Start();
        Flowing.Value = "of the start";
        var seen = new TaskCompletionSource<(ActivityTraceId? Trace, string? Flowing)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Listen("orders", _ =>
        {
            seen.SetResult((Activity.Current?.TraceId, Flowing.Value));
            return Task.CompletedTask;
        });
        _orders.Put("text");

        var host = await StartAsync();
        var (trace, flowing) = await seen.Task.WaitAsync(Patience, Cancellation);
        await host.StopAsync(Cancellation);

        trace.ShouldNotBe(activity.TraceId);
        flowing.ShouldBeNull();
        Activity.Current.ShouldBe(activity);
    }

    [Fact]
    public async Task The_polling_waits_until_the_host_takes_calls()
    {
        // TickerQ was not started yet, or somebody has stopped it
        _state.TakesCalls = false;
        var ran = CreateSignal();
        Listen("orders", _ =>
        {
            ran.SetResult();
            return Task.CompletedTask;
        });
        _orders.Put("text");

        var host = await StartAsync();
        var later = _clock.GetUtcNow().AddSeconds(20);
        await WaitWhileTimePasses(() => _clock.GetUtcNow() >= later);
        _orders.Polls.ShouldBeEmpty();

        _state.TakesCalls = true;
        await WaitWhileTimePasses(() => ran.Task.IsCompleted);
        await host.StopAsync(Cancellation);
        _events.ShouldBe(["orders-1 deleted"]);
    }

    [Fact]
    public async Task A_crumb_that_never_ends_does_not_stop_its_queue()
    {
        var second = CreateSignal();
        Listen("orders", message =>
        {
            if (message.MessageText == "endless")
            {
                return new TaskCompletionSource().Task;
            }

            second.SetResult();
            return Task.CompletedTask;
        });
        _orders.Put("endless");
        _orders.Put("second");

        var host = await StartAsync(static settings =>
        {
            settings.BatchSize = 1;
            settings.VisibilityTimeout = TimeSpan.FromSeconds(10);
        });
        await WaitWhileTimePasses(() => second.Task.IsCompleted);
        await host.StopAsync(Cancellation).WaitAsync(Patience, Cancellation);

        _log.Warnings.ShouldHaveSingleItem().ShouldContain("The VisibilityTimeout must be longer");
    }

    [Fact]
    public async Task An_application_without_a_client_of_the_queues_does_not_start()
    {
        _builder.Services.RemoveAll<QueueServiceClient>();
        Listen("orders");

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => StartAsync());

        failure.Message.ShouldStartWith("The crumb 'crumb of orders' listens to the queue 'orders', but the application has no QueueServiceClient");
    }

    [Fact]
    public async Task An_application_without_a_message_event_needs_no_client_of_the_queues()
    {
        _builder.Services.RemoveAll<QueueServiceClient>();

        var host = await StartAsync();
        await host.StopAsync(Cancellation);

        _log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_name_that_Azure_does_not_allow_stops_the_start_before_any_polling()
    {
        Listen("orders");
        Listen("MyQueue");

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => StartAsync());

        failure.Message.ShouldStartWith("The crumb 'crumb of MyQueue' listens to the queue 'MyQueue', which cannot be the name");
        _orders.Polls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Settings_that_cannot_work_stop_the_start_also_without_a_message_event()
    {
        await Should.ThrowAsync<OptionsValidationException>(() => StartAsync(static settings => settings.BatchSize = 0));
    }

    private static TaskCompletionSource CreateSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Listen(string queueKey, Func<MessageModel, Task>? run = null) =>
        _builder.Services.Configure<EventRegistryOptions>(registry => registry.RegisterEvent(new EventModel<MessageEventAttribute, MessageModel>
        {
            CrumbKey = $"crumb of {queueKey}",
            Event = new MessageEventAttribute { QueueKey = queueKey },
            Executor = (_, message) => run?.Invoke(message) ?? Task.CompletedTask,
        }));

    /// <summary>Adds a service after the events, so that it is the last one to start and the first one to stop.</summary>
    private LateService AddLateService()
    {
        var late = new LateService(() => _orders.Polls.Count);
        _builder.Services.AddMessageEventsOfOneProcess(null).AddSingleton<IHostedService>(late);
        return late;
    }

    private async Task<IHost> StartAsync(Action<MessagePoolingSettings>? configure = null, Action<IHost>? prepare = null)
    {
        _builder.Services.AddMessageEventsOfOneProcess(configure);
        _host = _builder.Build();
        prepare?.Invoke(_host);
        await _host.StartAsync(Cancellation);
        return _host;
    }

    /// <summary>Waits while a second of the polling is only a moment of the test.</summary>
    private async Task WaitWhileTimePasses(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(Patience);

        while (!condition())
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(5), patience.Token);
        }
    }

    /// <summary>Gives a polling that has not ended all it needs to take the message.</summary>
    private async Task PutAndLetTimePassAsync(string text)
    {
        _orders.Put(text);

        for (var i = 0; i < 20; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(10), CancellationToken.None);
        }
    }

    private sealed class LateService(Func<int> countPolls) : IHostedService
    {
        public int? PollsAtStart { get; private set; }

        public bool IsStopped { get; private set; }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
            PollsAtStart = countPolls();
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsStopped = true;
            return Task.CompletedTask;
        }
    }
}
