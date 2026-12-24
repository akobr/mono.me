using _42.Crumble.Testing;
using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Orleans.Runtime;
using Orleans.Timers;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>Each run of a message action is in the metric <c>crumble.actions</c> once.</summary>
public sealed class MessageActionCountTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Actions);
    private readonly Mock<QueueClient> _queue = new();

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task A_message_that_is_handled_and_deleted_is_one_success()
    {
        await ReceiveAsync(static () => Task.CompletedTask);

        _runs.Outcomes.ShouldBe(["success"]);
        _queue.Verify(static queue => queue.DeleteMessageAsync("id", "receipt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_message_whose_crumb_fails_is_one_failure_and_stays_in_the_queue()
    {
        await ReceiveAsync(static () => throw new InvalidOperationException("crumb"));

        _runs.Outcomes.ShouldBe(["failure"]);
        _queue.Verify(static queue => queue.DeleteMessageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_message_that_cannot_be_deleted_is_one_failure()
    {
        _queue
            .Setup(static queue => queue.DeleteMessageAsync("id", "receipt", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException("queue"));

        await ReceiveAsync(static () => Task.CompletedTask);

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    /// <summary>
    /// One tick of the reminder of the grain, with one message in the queue. The grain does not wait for the crumb, but
    /// nothing here is really asynchronous, so the run is over when the tick is.
    /// </summary>
    private async Task ReceiveAsync(Func<Task> crumb)
    {
        var action = new ActionModel<MessageActionAttribute, QueueMessage>
        {
            CrumbKey = "Tests.Crumb",
            Action = new MessageActionAttribute { QueueKey = "orders" },
            Executor = (_, _) => crumb(),
        };
        QueueMessage[] messages = [QueuesModelFactory.QueueMessage("id", "receipt", "text", dequeueCount: 1)];
        _queue
            .Setup(static queue => queue.ReceiveMessagesAsync(It.IsAny<int?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(messages, Mock.Of<Response>()));
        var state = new Mock<IPersistentState<MessagePoolingState>>();
        state.SetupProperty(static mock => mock.State, new MessagePoolingState(null, null));

        var grain = new MessageActionPoolingGrain(
            Mock.Of<IActionRegistry>(registry => registry.GetActions<MessageActionAttribute, QueueMessage>() == new[] { action }),
            Mock.Of<IReminderRegistry>(),
            Mock.Of<ITimerRegistry>(),
            Mock.Of<QueueServiceClient>(client => client.GetQueueClient("orders") == _queue.Object),
            state.Object,
            Mock.Of<IOptionsMonitor<MessagePoolingSettings>>(static options => options.CurrentValue == new MessagePoolingSettings()),
            Mock.Of<IGrainContext>(static context => context.GrainId == GrainId.Create("m", "MessagePooling:orders")),
            Mock.Of<IServiceProvider>(),
            NullLogger<MessageActionPoolingGrain>.Instance);

        await grain.ReceiveReminder("MessagePooling", new TickStatus(DateTime.UtcNow, TimeSpan.FromMinutes(1), DateTime.UtcNow));
    }
}
