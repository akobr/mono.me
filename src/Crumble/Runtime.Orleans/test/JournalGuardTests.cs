using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

#pragma warning disable xUnit1069 // a record that hangs takes no token, so there is nothing to cancel at the time limit

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class JournalGuardTests
{
    // a guard that does not limit the wait would hold the test for ever
    private const int TestLimit = 10_000;

    private readonly FakeTimeProvider _time = new();

    // each record that reached the journal, which answers when the test says so
    private readonly List<TaskCompletionSource> _records = [];
    private readonly TaskCompletionSource<Exception> _lateFailure = new();
    private JournalGuard _guard;

    public JournalGuardTests()
    {
        _guard = new JournalGuard(_time);
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_record_that_takes_too_long_is_a_timeout()
    {
        var recording = Record();
        _time.Advance(_guard.Timeout - TimeSpan.FromTicks(1));
        recording.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromTicks(1));

        await Should.ThrowAsync<TimeoutException>(recording);
    }

    [Fact(Timeout = TestLimit)]
    public async Task The_journal_gets_no_record_in_a_pause()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause - TimeSpan.FromTicks(1));

        await ShouldBeRefusedAsync(Record());

        _records.Count.ShouldBe(1);
    }

    [Fact(Timeout = TestLimit)]
    public async Task One_record_tries_the_journal_after_a_pause_and_the_others_do_not_wait()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause);

        var trial = Record();
        await ShouldBeRefusedAsync(Record());

        _records.Count.ShouldBe(2);
        trial.IsCompleted.ShouldBeFalse();
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_journal_that_answers_again_gets_all_records()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause);

        await AnswerAsync(Record());

        var another = Record();
        await AnswerAsync(Record());
        another.IsCompleted.ShouldBeFalse();
        _records.Count.ShouldBe(4);
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_journal_that_answers_with_a_quick_failure_gets_records_again()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause);
        var trial = Record();

        _records[1].SetException(new IOException("journal"));

        await Should.ThrowAsync<IOException>(trial);
        await AnswerAsync(Record());
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_journal_that_still_does_not_answer_gets_another_pause()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause);

        await TimeOutAsync();
        _time.Advance(_guard.Pause - TimeSpan.FromTicks(1));

        await ShouldBeRefusedAsync(Record());
        _records.Count.ShouldBe(2);
        _time.Advance(TimeSpan.FromTicks(1));
        await AnswerAsync(Record());
    }

    [Fact(Timeout = TestLimit)]
    public async Task One_record_at_a_time_tries_the_journal_when_the_pause_is_shorter_than_the_timeout()
    {
        _guard = new JournalGuard(_time) { Pause = _guard.Timeout / 5 };
        await TimeOutAsync();
        _time.Advance(_guard.Pause);
        var trial = Record();
        _time.Advance(_guard.Pause * 2);

        await ShouldBeRefusedAsync(Record());

        _records[1].SetResult();
        await trial;
        await AnswerAsync(Record());
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_trial_does_not_end_a_pause_that_started_after_it()
    {
        _guard = new JournalGuard(_time) { Pause = _guard.Timeout / 5 };
        var hanging = Record();
        _time.Advance(_guard.Pause * 3);
        var older = Record();
        _time.Advance(_guard.Pause * 2);
        await Should.ThrowAsync<TimeoutException>(hanging);
        _time.Advance(_guard.Pause);
        var trial = Record();

        _records[1].SetException(new IOException("journal"));
        await Should.ThrowAsync<IOException>(older);
        _records[2].SetResult();
        await trial;

        await ShouldBeRefusedAsync(Record());
        _time.Advance(_guard.Pause);
        await AnswerAsync(Record());
    }

    [Theory(Timeout = TestLimit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_slow_failure_makes_a_pause(bool isCanceled)
    {
        await FailSlowlyAsync(isCanceled);

        await ShouldBeRefusedAsync(Record());

        _records.Count.ShouldBe(1);
        _lateFailure.Task.IsCompleted.ShouldBeFalse();
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_journal_that_still_fails_slowly_gets_another_pause()
    {
        await TimeOutAsync();
        _time.Advance(_guard.Pause);

        await FailSlowlyAsync(isCanceled: false);
        _time.Advance(_guard.Pause - TimeSpan.FromTicks(1));

        await ShouldBeRefusedAsync(Record());
        _records.Count.ShouldBe(2);
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_slow_answer_makes_no_pause()
    {
        var recording = Record();
        _time.Advance(_guard.Timeout - TimeSpan.FromTicks(1));
        await AnswerAsync(recording);

        await AnswerAsync(Record());
    }

    [Fact]
    public void The_limits_are_the_documented_ones()
    {
        _guard.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
        _guard.Pause.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Theory(Timeout = TestLimit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_answer_to_a_record_from_before_the_pause_does_not_end_it(bool isFailure)
    {
        var hanging = Record();
        _time.Advance(_guard.Timeout - TimeSpan.FromMilliseconds(100));
        var older = Record();
        _time.Advance(TimeSpan.FromMilliseconds(100));
        await Should.ThrowAsync<TimeoutException>(hanging);

        if (isFailure)
        {
            _records[1].SetException(new IOException("journal"));
            await Should.ThrowAsync<IOException>(older);
        }
        else
        {
            _records[1].SetResult();
            await older;
        }

        await ShouldBeRefusedAsync(Record());
        _records.Count.ShouldBe(2);
    }

    [Theory(Timeout = TestLimit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_quick_failure_is_thrown_and_makes_no_pause(bool isAtOnce)
    {
        var failure = new IOException("journal");

        (await Should.ThrowAsync<IOException>(FailAfterAsync(TimeSpan.FromMilliseconds(499), failure, isAtOnce))).ShouldBeSameAs(failure);

        await AnswerAsync(Record());
        _lateFailure.Task.IsCompleted.ShouldBeFalse();
    }

    [Theory(Timeout = TestLimit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failure_after_half_a_second_makes_a_pause(bool isAtOnce)
    {
        await Should.ThrowAsync<IOException>(FailAfterAsync(TimeSpan.FromMilliseconds(500), new IOException("journal"), isAtOnce));

        await ShouldBeRefusedAsync(Record());
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_failure_after_the_timeout_is_reported()
    {
        await TimeOutAsync();
        var failure = new IOException("journal");

        _records[0].SetException(failure);

        (await _lateFailure.Task).ShouldBeSameAs(failure);
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_cancellation_after_the_timeout_is_reported()
    {
        await TimeOutAsync();

        _records[0].SetCanceled(TestContext.Current.CancellationToken);

        (await _lateFailure.Task).ShouldBeOfType<TaskCanceledException>();
    }

    private Task Record()
    {
        return _guard.RecordAsync(
            () =>
            {
                var record = new TaskCompletionSource();
                _records.Add(record);
                return record.Task;
            },
            _lateFailure.SetResult);
    }

    /// <summary>A refused record fails at once, so a record that waits for the journal does not hold the test.</summary>
    private static async Task ShouldBeRefusedAsync(Task recording)
    {
        recording.IsFaulted.ShouldBeTrue();
        await Should.ThrowAsync<TimeoutException>(recording);
    }

    /// <summary>A journal that works for a while before it returns, and then throws at once or gives a failed task.</summary>
    private Task FailAfterAsync(TimeSpan time, Exception failure, bool isAtOnce)
    {
        return _guard.RecordAsync(
            () =>
            {
                _time.Advance(time);
                return isAtOnce ? throw failure : Task.FromException(failure);
            },
            _lateFailure.SetResult);
    }

    /// <summary>Lets the last record fail shortly before its time is up, as a client with a time limit of its own does.</summary>
    private async Task FailSlowlyAsync(bool isCanceled)
    {
        var recording = Record();
        _time.Advance(_guard.Timeout - TimeSpan.FromTicks(1));

        if (isCanceled)
        {
            _records[^1].SetCanceled(TestContext.Current.CancellationToken);
            await Should.ThrowAsync<TaskCanceledException>(recording);
        }
        else
        {
            _records[^1].SetException(new IOException("journal"));
            await Should.ThrowAsync<IOException>(recording);
        }
    }

    private async Task TimeOutAsync()
    {
        var recording = Record();
        _time.Advance(_guard.Timeout);
        await Should.ThrowAsync<TimeoutException>(recording);
    }

    /// <summary>Answers the last record, which proves that the journal got it.</summary>
    private async Task AnswerAsync(Task recording)
    {
        recording.IsCompleted.ShouldBeFalse();
        _records[^1].SetResult();
        await recording;
    }
}
