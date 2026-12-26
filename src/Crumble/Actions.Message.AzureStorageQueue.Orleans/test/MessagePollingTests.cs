using Azure;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>When a silo polls a queue, and what it does when that fails.</summary>
public class MessagePollingTests
{
    private static readonly TimeSpan Min = TimeSpan.FromMilliseconds(100);

    private readonly Polling _polling = new Polling().With("crumb");

    [Fact]
    public async Task Each_poll_takes_as_many_messages_and_as_much_time_as_the_settings_say()
    {
        await _polling.Poll();
        _polling.Settings.BatchSize = 7;
        _polling.Settings.VisibilityTimeout = TimeSpan.FromMinutes(1);
        await _polling.Poll();

        _polling.Queue.Polls.ShouldBe([(4, TimeSpan.FromMinutes(15)), (7, TimeSpan.FromMinutes(1))]);
    }

    [Fact]
    public async Task The_pause_doubles_while_the_queue_is_empty_and_a_message_makes_it_short_again()
    {
        _polling.Settings.PoolingMaxInterval = 5 * Min;

        (await PausesOf(polls: 5)).ShouldBe([Min, 2 * Min, 4 * Min, 5 * Min, 5 * Min]);

        _polling.Queue.Put("text");
        (await PausesOf(polls: 3)).ShouldBe([Min, Min, 2 * Min]);
        _polling.Runs.ShouldBe(["crumb:text"]);
    }

    [Fact]
    public async Task There_is_no_pause_after_a_full_batch()
    {
        for (var i = 0; i < 6; i++)
        {
            _polling.Queue.Put("text");
        }

        (await PausesOf(polls: 2)).ShouldBe([TimeSpan.Zero, Min]);
    }

    [Fact]
    public async Task The_polling_goes_on_after_a_poll_that_failed()
    {
        _polling.Queue.ReceiveFailure = new RequestFailedException("storage");
        (await PausesOf(polls: 3)).ShouldBe([Min, 2 * Min, 4 * Min]);
        _polling.Log.Errors.Count().ShouldBe(3);

        _polling.Queue.ReceiveFailure = null;
        _polling.Queue.Put("text");
        await _polling.Poll();

        _polling.Runs.ShouldBe(["crumb:text"]);
    }

    [Fact]
    public async Task A_queue_that_does_not_exist_is_an_empty_one_with_one_warning()
    {
        _polling.Queue.ReceiveFailure = QueueInMemory.NotFound;
        (await PausesOf(polls: 3)).ShouldBe([Min, 2 * Min, 4 * Min]);

        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("The queue 'orders' does not exist.");
        _polling.Log.Errors.ShouldBeEmpty();

        _polling.Queue.ReceiveFailure = null;
        await _polling.Poll();
        _polling.Queue.ReceiveFailure = QueueInMemory.NotFound;
        await _polling.Poll();

        // it was there in the meantime, so this is news
        _polling.Log.Warnings.Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_message_that_the_client_cannot_decode_is_named_as_the_reason()
    {
        // what a client with Base64 throws for the whole batch when one message is plain text
        _polling.Queue.ReceiveFailure = new FormatException("The input is not a valid Base-64 string");

        (await _polling.Poll()).ShouldBe(Min);

        _polling.Log.Errors.ShouldHaveSingleItem().ShouldContain("QueueClientOptions.MessageDecodingFailed");
    }

    [Theory]
    [InlineData(typeof(OptionsValidationException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task Changed_settings_that_are_not_valid_leave_the_last_valid_ones(Type failure)
    {
        await _polling.Poll();

        // a number out of its limits, or a text that the configuration cannot convert into one
        _polling.SettingsFailure = failure == typeof(OptionsValidationException)
            ? new OptionsValidationException(string.Empty, typeof(MessagePoolingSettings), ["BatchSize"])
            : new InvalidOperationException("Failed to convert configuration value 'three'");
        _polling.Queue.Put("text");

        await _polling.Poll();

        _polling.Runs.ShouldBe(["crumb:text"]);
        _polling.Queue.Polls.ShouldBe([(4, TimeSpan.FromMinutes(15)), (4, TimeSpan.FromMinutes(15))]);
        _polling.Log.Errors.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_polling_that_stops_ends_with_the_messages_that_it_has()
    {
        var started = new TaskCompletionSource();
        var end = new TaskCompletionSource();
        using var stop = new CancellationTokenSource();
        _polling.With("slow", _ =>
        {
            started.SetResult();
            return end.Task;
        });
        _polling.Queue.Put("text");

        var run = _polling.Run(stop.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        _polling.Queue.Put("too late");
        run.IsCompleted.ShouldBeFalse();

        end.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Events.ShouldBe(["orders-1 deleted"]);
        _polling.Queue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("too late");
        _polling.Queue.Polls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_messages_of_a_receive_that_the_stop_meets_still_run()
    {
        // the queue has hidden them already, so they would come again only after their visibility timeout
        var answer = new TaskCompletionSource();
        _polling.Queue.ReceiveAnswer = answer.Task;
        _polling.Queue.Put("text");
        using var stop = new CancellationTokenSource();
        var run = _polling.Run(stop.Token);

        await stop.CancelAsync();
        answer.SetResult();

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Events.ShouldBe(["orders-1 deleted"]);
    }

    [Fact]
    public async Task A_queue_that_does_not_answer_does_not_keep_the_silo_from_stopping()
    {
        _polling.Queue.ReceiveAnswer = new TaskCompletionSource().Task;
        using var stop = new CancellationTokenSource();
        var run = _polling.Run(stop.Token);

        await stop.CancelAsync();

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Queue.Polls.ShouldHaveSingleItem();
        _polling.Log.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Messages_that_cannot_be_settled_do_not_keep_the_silo_from_stopping(bool hasPoisonQueue)
    {
        var never = new TaskCompletionSource().Task;
        _polling.PoisonQueue.IsCreated = hasPoisonQueue;
        _polling.Queue.SettleAnswer = _polling.PoisonQueue.SettleAnswer = never;
        _polling.With("other", static message => message.MessageText == "good" ? Task.CompletedTask : throw new InvalidOperationException("bad"));
        var good = _polling.Queue.Put("good");
        _polling.Queue.Put("poison", deliveries: 2);
        _polling.ProgressOf(_polling.Queue.Put("save")).Answer = never;
        _polling.ProgressOf(_polling.Queue.Put("read", deliveries: 1)).Answer = never;
        using var stop = new CancellationTokenSource();
        var run = _polling.Run(stop.Token);

        await stop.CancelAsync();

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Queue.Bodies.Count().ShouldBe(4);
        _polling.Log.Errors.Count(static text => text.Contains("could not be settled", StringComparison.Ordinal)).ShouldBe(4);

        // only the deletion is missing, and the next silo does nothing else
        _polling.ProgressOf(good).Left.ShouldBe([]);
    }

    [Fact]
    public async Task A_record_that_cannot_be_cleared_does_not_keep_the_silo_from_stopping()
    {
        // the storage hangs only after it has said which crumbs are left
        var id = _polling.Queue.Put("text", deliveries: 1);
        _polling.With("slow", _ =>
        {
            _polling.ProgressOf(id).Answer = new TaskCompletionSource().Task;
            return Task.CompletedTask;
        });
        await _polling.ProgressOf(id).SaveCrumbsLeft(["slow"]);
        using var stop = new CancellationTokenSource();
        var run = _polling.Run(stop.Token);

        await stop.CancelAsync();

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Events.ShouldBe([$"{id} deleted"]);
        _polling.Log.Errors.ShouldBeEmpty();
        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("its record could not be cleared");
    }

    [Fact]
    public async Task The_polling_stops_in_its_pause()
    {
        _polling.Settings.PoolingMinInterval = _polling.Settings.PoolingMaxInterval = TimeSpan.FromHours(1);
        using var stop = new CancellationTokenSource();
        var run = _polling.Run(stop.Token);

        await stop.CancelAsync();

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _polling.Queue.Polls.ShouldHaveSingleItem();
    }

    private async Task<List<TimeSpan>> PausesOf(int polls)
    {
        var pauses = new List<TimeSpan>();

        for (var i = 0; i < polls; i++)
        {
            pauses.Add(await _polling.Poll());
        }

        return pauses;
    }
}
