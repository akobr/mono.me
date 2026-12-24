using Shouldly;
using Xunit;

#pragma warning disable xUnit1069 // a record that hangs takes no token, so there is nothing to cancel at the time limit

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>What the journal gets from a run of a crumb, and what its failure does to the crumb.</summary>
public class JournalTests
{
    private const string Beginning = "beginning";
    private const string End = "end";
    private const string Crumb = "crumb";

    // a crumb that waits for a journal that never answers would hold the test for ever
    private const int TestLimit = 10_000;

    [Fact]
    public async Task The_crumb_starts_when_its_beginning_is_recorded()
    {
        var journal = new Journal();
        var recorded = new TaskCompletionSource();
        journal.OnBeginning = () => recorded.Task;

        var running = new CrumbRun().With<IJournalClient>(journal).ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldBe([Beginning]);
        recorded.SetResult();
        await running;
        journal.Events.ShouldBe([Beginning, Crumb, End]);
    }

    [Fact]
    public async Task The_caller_gets_the_answer_when_the_end_is_recorded()
    {
        var journal = new Journal();
        var recorded = new TaskCompletionSource();
        journal.OnEnd = () => recorded.Task;

        var running = new CrumbRun().With<IJournalClient>(journal).ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldBe([Beginning, Crumb, End]);
        running.IsCompleted.ShouldBeFalse();
        recorded.SetResult();
        await running;
    }

    [Theory]
    [InlineData(Beginning, false)]
    [InlineData(Beginning, true)]
    [InlineData(End, false)]
    [InlineData(End, true)]
    public async Task A_failure_of_the_journal_is_logged_and_the_crumb_completes(string part, bool isLater)
    {
        var journal = new Journal();
        var failure = journal.Break(part, isLater);
        var run = new CrumbRun().With<IJournalClient>(journal);

        await run.ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldContain(Crumb);
        var (message, exception) = run.Log.Errors.ShouldHaveSingleItem();
        exception.ShouldBeSameAs(failure);
        message.ShouldContain(part);
        message.ShouldContain(CrumbRun.CrumbKey);
        message.ShouldContain(run.Context.ExecutionContext.Id.ToString());
        message.ShouldContain(run.Context.ExecutionContext.ContextKey);
        run.Context.Exception.ShouldBeNull();
    }

    [Theory]
    [InlineData(Beginning, false)]
    [InlineData(Beginning, true)]
    [InlineData(End, false)]
    [InlineData(End, true)]
    public async Task A_failure_of_the_journal_does_not_hide_the_one_of_the_crumb(string part, bool isLater)
    {
        var journal = new Journal();
        var journalFailure = journal.Break(part, isLater);
        var failure = new InvalidOperationException("crumb");
        var run = new CrumbRun().With<IJournalClient>(journal);

        (await Should.ThrowAsync<InvalidOperationException>(() => run.ExecuteAsync(() => throw failure))).ShouldBeSameAs(failure);

        run.Log.Exceptions.ShouldBe([journalFailure, failure], ignoreOrder: true);
    }

    [Fact]
    public async Task An_end_without_a_beginning_is_not_recorded()
    {
        var journal = new Journal();
        journal.Break(Beginning, isLater: true);

        await new CrumbRun().With<IJournalClient>(journal).ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldBe([Beginning, Crumb]);
    }

    [Theory(Timeout = TestLimit)]
    [InlineData(Beginning)]
    [InlineData(End)]
    public async Task A_journal_that_does_not_answer_does_not_hold_the_crumb(string part)
    {
        var journal = new Journal();
        journal.On(part, static () => new TaskCompletionSource().Task);
        var run = new CrumbRun()
            .With<IJournalClient>(journal)
            .With(new JournalGuard { Timeout = TimeSpan.FromMilliseconds(20) });

        await run.ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldContain(Crumb);
        var (message, exception) = run.Log.Errors.ShouldHaveSingleItem();
        exception.ShouldBeOfType<TimeoutException>();
        message.ShouldContain(part);
    }

    [Fact(Timeout = TestLimit)]
    public async Task A_journal_that_does_not_answer_holds_only_the_first_crumb()
    {
        var journal = new Journal { OnBeginning = static () => new TaskCompletionSource().Task };
        var guard = new JournalGuard { Timeout = TimeSpan.FromMilliseconds(20) };
        var first = new CrumbRun().With<IJournalClient>(journal).With(guard);
        var second = new CrumbRun().With<IJournalClient>(journal).With(guard);

        await first.ExecuteAsync(() => journal.Events.Add(Crumb));
        await second.ExecuteAsync(() => journal.Events.Add(Crumb));

        journal.Events.ShouldBe([Beginning, Crumb, Crumb]);
        var (message, exception) = second.Log.Errors.ShouldHaveSingleItem();
        exception.ShouldBeOfType<TimeoutException>();
        message.ShouldContain(second.Context.ExecutionContext.Id.ToString());
    }

    [Fact(Timeout = TestLimit)]
    public async Task The_cause_of_a_timeout_is_logged_when_it_is_known()
    {
        var answer = new TaskCompletionSource();
        var run = new CrumbRun()
            .With<IJournalClient>(new Journal { OnBeginning = () => answer.Task })
            .With(new JournalGuard { Timeout = TimeSpan.FromMilliseconds(20) });
        await run.ExecuteAsync(static () => { });

        var cause = new IOException("connection refused");
        answer.SetException(cause);

        var message = await run.Log.WarningWithAsync(cause);
        message.ShouldContain(Beginning);
        message.ShouldContain(run.Context.ExecutionContext.Id.ToString());
        run.Log.Exceptions.ShouldHaveSingleItem().ShouldBeOfType<TimeoutException>();
    }

    [Fact]
    public async Task The_end_of_a_crumb_that_failed_has_its_failure()
    {
        var journal = new Journal();
        var failure = new InvalidOperationException("crumb");
        var run = new CrumbRun().With<IJournalClient>(journal);

        await Should.ThrowAsync<InvalidOperationException>(() => run.ExecuteAsync(() => throw failure));

        journal.Events.ShouldBe([Beginning, End]);
        journal.FailureAtTheEnd.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task The_end_of_a_crumb_whose_middleware_failed_has_that_failure()
    {
        var journal = new Journal();
        var failure = new InvalidOperationException("middleware");
        var run = new CrumbRun()
            .With<IJournalClient>(journal)
            .WithMiddleware(async crumb =>
            {
                await crumb();
                throw failure;
            });

        (await Should.ThrowAsync<InvalidOperationException>(() => run.ExecuteAsync(() => journal.Events.Add(Crumb)))).ShouldBeSameAs(failure);

        journal.Events.ShouldBe([Beginning, Crumb, End]);
        journal.FailureAtTheEnd.ShouldBeSameAs(failure);
        run.Log.Exceptions.ShouldBe([failure]);
    }

    [Fact]
    public async Task The_end_of_a_crumb_whose_failure_a_middleware_translates_has_the_one_of_the_crumb()
    {
        var journal = new Journal();
        var failure = new InvalidOperationException("crumb");
        var run = new CrumbRun()
            .With<IJournalClient>(journal)
            .WithMiddleware(static async crumb =>
            {
                try
                {
                    await crumb();
                }
                catch (Exception exception)
                {
                    throw new NotSupportedException("translated", exception);
                }
            });

        await Should.ThrowAsync<NotSupportedException>(() => run.ExecuteAsync(() => throw failure));

        journal.FailureAtTheEnd.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task A_crumb_that_a_middleware_runs_again_is_recorded_once_with_its_last_result()
    {
        var journal = new Journal();
        var tries = 0;
        var run = new CrumbRun().With<IJournalClient>(journal).WithMiddleware(RunAgainAfterFailure);

        await run.ExecuteAsync(() =>
        {
            if (++tries == 1)
            {
                throw new InvalidOperationException("first try");
            }
        });

        tries.ShouldBe(2);
        journal.Events.ShouldBe([Beginning, End]);
        journal.FailureAtTheEnd.ShouldBeNull();
    }

    private static async Task RunAgainAfterFailure(Func<Task> crumb)
    {
        try
        {
            await crumb();
        }
        catch (InvalidOperationException)
        {
            await crumb();
        }
    }

    /// <summary>Remembers what it was asked to record, in the order it was asked.</summary>
    private sealed class Journal : IJournalClient
    {
        public List<string> Events { get; } = [];

        public Exception? FailureAtTheEnd { get; private set; }

        public Func<Task> OnBeginning { get; set; } = static () => Task.CompletedTask;

        public Func<Task> OnEnd { get; set; } = static () => Task.CompletedTask;

        public void On(string part, Func<Task> action)
        {
            if (part == Beginning)
            {
                OnBeginning = action;
            }
            else
            {
                OnEnd = action;
            }
        }

        /// <summary>Makes a part fail, at once or after the journal has returned a task.</summary>
        public Exception Break(string part, bool isLater)
        {
            var failure = new IOException("journal");
            On(part, isLater ? FailLater : () => throw failure);
            return failure;

            async Task FailLater()
            {
                await Task.Yield();
                throw failure;
            }
        }

        public Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context)
        {
            Events.Add(Beginning);
            return OnBeginning();
        }

        public Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context)
        {
            Events.Add(End);
            FailureAtTheEnd = context.Exception;
            return OnEnd();
        }
    }
}
