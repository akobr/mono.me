using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

public class MessageReceiversTests
{
    [Fact]
    public void The_crumbs_are_grouped_by_their_queue_and_each_is_there_once()
    {
        // the same queue twice, once by its default name
        ActionModel<MessageActionAttribute, MessageModel>[] actions =
            [Create("one", null), Create("one", "messages"), Create("one", "orders"), Create("two", "orders")];

        var queues = Mock.Of<IActionRegistry>(registry => registry.GetActions<MessageActionAttribute, MessageModel>() == actions)
            .GetMessageReceivers()
            .Select(static queue => $"{queue.Key}: {string.Join(", ", queue.Select(static receiver => receiver.CrumbKey))}");

        queues.ShouldBe(["messages: one", "orders: one, two"]);
    }

    private static ActionModel<MessageActionAttribute, MessageModel> Create(string crumbKey, string? queueKey) => new()
    {
        CrumbKey = crumbKey,
        Action = new MessageActionAttribute { QueueKey = queueKey },
        Executor = static (_, _) => Task.CompletedTask,
    };
}
