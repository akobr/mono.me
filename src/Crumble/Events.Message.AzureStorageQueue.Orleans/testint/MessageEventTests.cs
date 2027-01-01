using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>
/// Messages in queues of Azurite run the crumbs of a host with <c>AddMessageEvents()</c>. The tests of each host have this file
/// and a <see cref="QueueHostFixture"/> of their own.
/// </summary>
public class MessageEventTests(QueueHostFixture fixture) : QueueTest, IClassFixture<QueueHostFixture>
{
    [Fact]
    public async Task Messages_run_their_crumb_as_text_and_are_deleted()
    {
        var queue = fixture.Queues.GetQueueClient("texts");
        var texts = Enumerable.Range(1, 50).Select(static number => $"text {number}").ToArray();

        foreach (var text in texts)
        {
            await queue.SendMessageAsync(text, Cancellation);
        }

        await WaitForCount(queue, 0);
        RunsOf(nameof(QueueCrumbs.Text)).ShouldBe(texts, ignoreOrder: true);

        // the polling has reached its longest pause, and goes on
        await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
        await queue.SendMessageAsync(string.Empty, Cancellation);

        await WaitForCount(queue, 0);
        RunsOf(nameof(QueueCrumbs.Text)).ShouldBe([.. texts, string.Empty], ignoreOrder: true);
    }

    [Fact]
    public async Task A_message_runs_its_crumb_as_a_model_and_is_deleted()
    {
        // the queue of an event that names none
        var queue = fixture.Queues.GetQueueClient("messages");

        var sent = await queue.SendMessageAsync("""{ "order": 42 }""", Cancellation);

        await WaitForCount(queue, 0);
        QueueCrumbs.Models.ShouldBe([new MessageModel { MessageId = sent.Value.MessageId, MessageText = """{ "order": 42 }""" }]);
    }

    [Fact]
    public async Task Only_the_crumb_that_failed_runs_again()
    {
        var queue = fixture.Queues.GetQueueClient("shared");

        await queue.SendMessageAsync("text", Cancellation);

        await WaitForCount(queue, 0);
        RunsOf(nameof(QueueCrumbs.Weak)).Count().ShouldBe(3);
        RunsOf(nameof(QueueCrumbs.Good)).ShouldBe(["text"]);
        (await fixture.Queues.GetQueueClient("shared-poison").ExistsAsync(Cancellation)).Value.ShouldBeFalse();
    }

    [Fact]
    public async Task A_message_that_keeps_failing_ends_in_the_poison_queue()
    {
        var queue = fixture.Queues.GetQueueClient("failing");

        await queue.SendMessageAsync("text", Cancellation);

        await WaitForCount(queue, 0);
        RunsOf(nameof(QueueCrumbs.Bad)).Count().ShouldBe(AzuriteFixture.MaxDequeueCount);
        var poison = (await fixture.Queues.GetQueueClient("failing-poison").ReceiveMessagesAsync(32, cancellationToken: Cancellation)).Value;
        poison.ShouldHaveSingleItem().MessageText.ShouldBe("text");

        // what the API answers for a message that never expires
        poison[0].ExpiresOn!.Value.Year.ShouldBe(9999);
    }

    [Fact]
    public async Task A_message_stays_until_its_last_crumb_has_ended()
    {
        var queue = fixture.Queues.GetQueueClient("slow");

        await queue.SendMessageAsync("text", Cancellation);
        await WaitForRun(nameof(QueueCrumbs.Slow));
        await WaitForRun(nameof(QueueCrumbs.Quick));
        await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        (await CountOf(queue)).ShouldBe(1);

        QueueCrumbs.SlowEnd.SetResult();
        await WaitForCount(queue, 0);
    }

    [Fact]
    public async Task A_queue_that_is_created_after_the_start_works_too()
    {
        var queue = fixture.Queues.GetQueueClient("late");
        await Task.Delay(TimeSpan.FromSeconds(1), Cancellation);

        await queue.CreateAsync(cancellationToken: Cancellation);
        await queue.SendMessageAsync("text", Cancellation);

        await WaitForCount(queue, 0);
        RunsOf(nameof(QueueCrumbs.Late)).ShouldBe(["text"]);
    }
}
