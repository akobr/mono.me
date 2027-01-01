using Azure;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>What happens to one message in each of its deliveries.</summary>
public class MessageDeliveryTests
{
    private readonly Polling _polling = new();

    [Fact]
    public async Task A_message_is_deleted_when_its_crumb_succeeded()
    {
        MessageModel? got = null;
        _polling.With("crumb", message =>
        {
            got = message;
            return Task.CompletedTask;
        });
        var id = _polling.Queue.Put("text");

        await _polling.Poll();

        got.ShouldBe(new MessageModel { MessageId = id, MessageText = "text" });
        _polling.Events.ShouldBe([$"{id} deleted"]);

        // most messages succeed at once, and those must not need the storage of the progress
        _polling.ProgressOf(id).Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_without_a_body_is_an_empty_text()
    {
        var texts = new List<string?>();
        _polling.With("crumb", message =>
        {
            texts.Add(message.MessageText);
            throw new InvalidOperationException("bad");
        });
        _polling.Queue.Put(body: null, deliveries: 2);

        await _polling.Poll();

        texts.ShouldBe([string.Empty]);
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem().ShouldNotBeNull().ToArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_run_of_a_crumb_has_its_own_scoped_services()
    {
        _polling.With("one").With("two", static _ => throw new InvalidOperationException("two"));
        _polling.Queue.Put("text");

        await _polling.Poll();

        _polling.ScopedServices.Distinct().Count().ShouldBe(2);
        _polling.ScopedServices.ShouldAllBe(static service => service.IsDisposed);
    }

    [Fact]
    public async Task The_messages_of_a_poll_run_at_the_same_time()
    {
        var end = new TaskCompletionSource();
        _polling.With("crumb", _ => end.Task);
        _polling.Queue.Put("one");
        _polling.Queue.Put("two");

        var poll = _polling.Poll();

        _polling.Runs.ShouldBe(["crumb:one", "crumb:two"]);
        end.SetResult();
        await poll;
        _polling.Queue.Bodies.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_stays_until_its_last_crumb_has_ended()
    {
        var slow = new TaskCompletionSource();
        _polling.With("slow", _ => slow.Task).With("quick");
        _polling.Queue.Put("text");

        var poll = _polling.Poll();
        _polling.Runs.ShouldBe(["slow:text", "quick:text"]);
        _polling.Events.ShouldBeEmpty();

        // the poll is not over, so this host receives nothing else in the meantime
        poll.IsCompleted.ShouldBeFalse();

        slow.SetResult();
        await poll;
        _polling.Events.ShouldBe(["orders-1 deleted"]);
    }

    [Fact]
    public async Task Only_the_crumb_that_failed_runs_again()
    {
        var failures = 2;
        _polling.With("good").With("weak", _ => failures-- > 0 ? throw new InvalidOperationException("weak") : Task.CompletedTask);
        var id = _polling.Queue.Put("text");

        await _polling.Poll();
        await _polling.PollAgain();
        _polling.Events.ShouldBeEmpty();
        await _polling.PollAgain();

        _polling.Runs.ShouldBe(["good:text", "weak:text", "weak:text", "weak:text"]);
        _polling.Events.ShouldBe([$"{id} deleted"]);

        // the second delivery had nothing new to save
        _polling.ProgressOf(id).Calls.ShouldBe(["save", "read", "read", "clear"]);
    }

    [Fact]
    public async Task Crumbs_that_succeed_in_different_deliveries_are_all_done()
    {
        _polling
            .With("first", SucceedIn(1))
            .With("second", SucceedIn(2))
            .With("third", SucceedIn(3));
        _polling.Queue.Put("text");

        await _polling.Poll();
        await _polling.PollAgain();
        await _polling.PollAgain();

        _polling.Runs.ShouldBe(["first:text", "second:text", "third:text", "second:text", "third:text", "third:text"]);
        _polling.Events.ShouldBe(["orders-1 deleted"]);

        static Func<MessageModel, Task> SucceedIn(int delivery) => _ => --delivery > 0
            ? Task.FromException(new InvalidOperationException("not yet"))
            : Task.CompletedTask;
    }

    [Fact]
    public async Task A_message_that_keeps_failing_goes_to_the_poison_queue_after_its_last_delivery()
    {
        // bytes that are no text: the poison queue gets what was sent
        _polling.PoisonQueue.IsCreated = false;
        var body = BinaryData.FromBytes(new byte[] { 0xC3, 0x28, 0x00 });
        _polling.With("good").With("bad", static _ => throw new InvalidOperationException("bad"));
        var id = _polling.Queue.Put(body);

        await _polling.Poll();
        await _polling.PollAgain();
        _polling.Events.ShouldBeEmpty();
        await _polling.PollAgain();

        _polling.Runs.Count(static run => run.StartsWith("bad", StringComparison.Ordinal)).ShouldBe(3);
        _polling.Runs.Count(static run => run.StartsWith("good", StringComparison.Ordinal)).ShouldBe(1);

        // first the copy that never expires, then the deletion: a crash between them must not lose the message
        _polling.Events.ShouldBe(["orders-poison created", "orders-poison-1 sent for -00:00:01", $"{id} deleted"]);
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem()!.ToArray().ShouldBe(body.ToArray());
        _polling.ProgressOf(id).Left.ShouldBeNull();
        _polling.Log.Errors.ShouldHaveSingleItem().ShouldContain("Crumbs that are not known to have succeeded: bad.");
    }

    [Fact]
    public async Task A_message_with_more_deliveries_than_allowed_goes_to_the_poison_queue_without_a_run()
    {
        _polling.With("crumb");
        var id = _polling.Queue.Put("text", deliveries: 3);

        await _polling.Poll();

        _polling.Runs.ShouldBeEmpty();
        _polling.ProgressOf(id).Calls.ShouldBe(["read"]);
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("text");
    }

    [Fact]
    public async Task A_message_that_would_expire_before_it_comes_again_goes_to_the_poison_queue_after_its_first_failure()
    {
        // it is visible after its timeout, but the next poll can be a pause and the longest run of another crumb away
        var nextPoll = _polling.Settings.VisibilityTimeout + _polling.Settings.PoolingMaxInterval + Polling.ResponseTimeout;
        _polling.With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("long", timeToLive: nextPoll + TimeSpan.FromSeconds(1));
        _polling.Queue.Put("short", timeToLive: nextPoll);

        await _polling.Poll();

        _polling.Queue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("long");
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("short");
    }

    [Fact]
    public async Task A_message_that_expires_goes_to_the_poison_queue_also_when_it_is_not_known_which_crumbs_are_left()
    {
        _polling.With("crumb");
        var id = _polling.Queue.Put("text", deliveries: 1, timeToLive: _polling.Settings.VisibilityTimeout);
        await _polling.ProgressOf(id).SaveCrumbsLeft(["crumb"]);
        _polling.ProgressOf(id).ReadFailure = new InvalidOperationException("storage");

        await _polling.Poll();

        // the crumb can have succeeded before
        _polling.Runs.ShouldBeEmpty();
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();

        // the storage can answer again, and no other delivery would clear it
        _polling.ProgressOf(id).Left.ShouldBeNull();
    }

    [Fact]
    public async Task A_message_whose_record_cannot_be_cleared_is_done_all_the_same()
    {
        _polling.With("crumb");
        var id = _polling.Queue.Put("text", deliveries: 1);
        await _polling.ProgressOf(id).SaveCrumbsLeft(["crumb"]);
        _polling.ProgressOf(id).ClearFailure = new InvalidOperationException("storage");

        await _polling.Poll();

        // no error that says it comes again
        _polling.Events.ShouldBe([$"{id} deleted"]);
        _polling.Log.Errors.ShouldBeEmpty();
        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("its record could not be cleared");
    }

    [Fact]
    public async Task A_message_that_is_gone_when_its_crumbs_have_ended_leaves_nothing_behind()
    {
        _polling.With("crumb");
        _polling.Queue.DeleteFailure = QueueInMemory.MessageNotFound;
        var first = _polling.Queue.Put("first");
        var second = _polling.Queue.Put("second", deliveries: 1);
        await _polling.ProgressOf(second).SaveCrumbsLeft(["crumb"]);

        await _polling.Poll();

        // it does not come again, so nobody would clear what is saved now
        _polling.ProgressOf(first).Calls.ShouldBeEmpty();
        _polling.ProgressOf(second).Left.ShouldBeNull();
        _polling.Log.Errors.ShouldBeEmpty();
        _polling.Log.Warnings.Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_message_waits_for_a_crumb_that_only_another_host_has()
    {
        // a rolling deployment, or a step back to the version before: the crumb 'new' failed on another host
        _polling.With("old");
        var id = _polling.Queue.Put("text", deliveries: 1);
        await _polling.ProgressOf(id).SaveCrumbsLeft(["new"]);

        await _polling.Poll();
        _polling.Queue.Bodies.ShouldHaveSingleItem();
        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("The crumb 'new' has not succeeded");
        await _polling.PollAgain();

        _polling.Runs.ShouldBeEmpty();
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();
        _polling.Log.Errors.ShouldHaveSingleItem().ShouldContain("Crumbs that are not known to have succeeded: new.");
    }

    [Fact]
    public async Task A_message_that_cannot_go_to_the_poison_queue_stays()
    {
        _polling.PoisonQueue.SendFailure = new RequestFailedException("poison");
        _polling.With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("text", deliveries: 2);

        await _polling.Poll();
        _polling.Queue.Bodies.ShouldHaveSingleItem();

        _polling.PoisonQueue.SendFailure = null;
        await _polling.PollAgain();
        _polling.Runs.ShouldBe(["bad:text"]);
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_message_that_cannot_go_to_the_poison_queue_does_not_run_again_what_has_succeeded()
    {
        // it expires soon, so its first delivery is the last one, but it can come again before that
        _polling.PoisonQueue.SendFailure = new RequestFailedException("poison");
        _polling.With("good").With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("text", timeToLive: _polling.Settings.VisibilityTimeout + TimeSpan.FromSeconds(1));

        await _polling.Poll();
        _polling.PoisonQueue.SendFailure = null;
        await _polling.PollAgain();

        _polling.Runs.ShouldBe(["good:text", "bad:text", "bad:text"]);
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();
        _polling.Log.Errors.Last().ShouldContain("Crumbs that are not known to have succeeded: bad.");
    }

    [Fact]
    public async Task What_is_saved_stays_when_it_cannot_be_read_and_the_message_cannot_go_to_the_poison_queue()
    {
        _polling.PoisonQueue.SendFailure = new RequestFailedException("poison");
        _polling.With("good").With("bad");
        var id = _polling.Queue.Put("text", deliveries: 3);
        await _polling.ProgressOf(id).SaveCrumbsLeft(["bad"]);
        _polling.ProgressOf(id).ReadFailure = new InvalidOperationException("storage");

        await _polling.Poll();

        _polling.Runs.ShouldBeEmpty();
        _polling.ProgressOf(id).Left.ShouldBe(["bad"]);
    }

    [Fact]
    public async Task A_message_that_cannot_be_deleted_does_not_run_its_crumbs_again()
    {
        _polling.Queue.DeleteFailure = new RequestFailedException("delete");
        _polling.With("one").With("two");

        // its last delivery: the next one has a higher count, and is not a failure all the same
        var id = _polling.Queue.Put("text", deliveries: 2);

        await _polling.Poll();
        _polling.Queue.DeleteFailure = null;
        await _polling.PollAgain();

        _polling.Runs.ShouldBe(["one:text", "two:text"]);
        _polling.Events.ShouldBe([$"{id} deleted"]);
        _polling.ProgressOf(id).Left.ShouldBeNull();
    }

    [Theory]
    [InlineData(404)]
    [InlineData(400)]
    public async Task A_message_that_another_host_can_have_received_leaves_what_that_host_needs(int status)
    {
        // the crumb took longer than its message was hidden: Azurite answers 400, and the service can answer 404
        _polling.Settings.VisibilityTimeout = TimeSpan.Zero;
        _polling.With("good").With("weak");
        _polling.Queue.DeleteFailure = status == 404 ? QueueInMemory.MessageNotFound : QueueInMemory.ReceiptMismatch;
        var id = _polling.Queue.Put("text", deliveries: 1);
        await _polling.ProgressOf(id).SaveCrumbsLeft(["weak"]);

        await _polling.Poll();

        // all crumbs have succeeded here, so the other host does not have to run one again
        _polling.Runs.ShouldBe(["weak:text"]);
        _polling.ProgressOf(id).Left.ShouldBe([]);
        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("The VisibilityTimeout must be longer.");
        _polling.Log.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_in_the_poison_queue_that_cannot_be_deleted_goes_there_only_once()
    {
        _polling.Queue.DeleteFailure = new RequestFailedException("delete");
        _polling.With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("text", deliveries: 2);

        await _polling.Poll();
        _polling.Queue.DeleteFailure = null;
        await _polling.PollAgain();

        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task No_crumb_runs_when_it_is_not_known_which_ones_are_left()
    {
        _polling.With("good").With("bad", static _ => throw new InvalidOperationException("bad"));
        var id = _polling.Queue.Put("text");
        await _polling.Poll();
        _polling.Runs.Clear();

        _polling.ProgressOf(id).ReadFailure = new InvalidOperationException("storage");
        await _polling.PollAgain();

        _polling.Queue.Bodies.ShouldHaveSingleItem();
        _polling.PoisonQueue.Bodies.ShouldBeEmpty();
        await _polling.PollAgain();
        await _polling.PollAgain();

        // it would come again until it expires, and then nobody would have it
        _polling.Runs.ShouldBeEmpty();
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_message_that_fails_does_not_touch_the_others_of_its_poll()
    {
        _polling.With("crumb", static message => message.MessageText == "bad"
            ? throw new InvalidOperationException("bad")
            : Task.CompletedTask);
        _polling.Queue.Put("one");
        _polling.Queue.Put("bad");
        _polling.Queue.Put("two");

        await _polling.Poll();

        _polling.Events.ShouldBe(["orders-1 deleted", "orders-3 deleted"]);
    }
}
