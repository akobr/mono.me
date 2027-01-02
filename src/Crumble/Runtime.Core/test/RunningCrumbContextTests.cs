using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

public class RunningCrumbContextTests
{
    [Fact]
    public void A_context_runs_until_its_scope_is_disposed_and_the_one_before_runs_again()
    {
        var outer = new CrumbExecutionContext();
        var inner = new CrumbExecutionContext();

        RunningCrumbContext.Current.ShouldBeNull();

        using (RunningCrumbContext.Enter(outer))
        {
            RunningCrumbContext.Current.ShouldBeSameAs(outer);

            using (RunningCrumbContext.Enter(inner))
            {
                RunningCrumbContext.Current.ShouldBeSameAs(inner);
            }

            RunningCrumbContext.Current.ShouldBeSameAs(outer);
        }

        RunningCrumbContext.Current.ShouldBeNull();
    }

    [Fact]
    public void A_scope_restores_only_once()
    {
        var first = RunningCrumbContext.Enter(new CrumbExecutionContext());
        first.Dispose();
        var second = new CrumbExecutionContext();

        using (RunningCrumbContext.Enter(second))
        {
            first.Dispose();

            RunningCrumbContext.Current.ShouldBeSameAs(second);
        }
    }

    [Fact]
    public void A_scope_restores_also_after_an_inner_one_that_was_never_disposed()
    {
        using (RunningCrumbContext.Enter(new CrumbExecutionContext()))
        {
            _ = RunningCrumbContext.Enter(new CrumbExecutionContext());
        }

        RunningCrumbContext.Current.ShouldBeNull();
    }

    [Fact]
    public async Task A_context_entered_in_an_async_method_ends_with_the_method()
    {
        await EnterAndAwait(new CrumbExecutionContext());

        RunningCrumbContext.Current.ShouldBeNull();
    }

    [Fact]
    public async Task A_started_task_keeps_the_context_it_started_with()
    {
        var context = new CrumbExecutionContext();
        Task<ICrumbExecutionContext?> started;

        using (RunningCrumbContext.Enter(context))
        {
            started = Task.Run(async () =>
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
                return RunningCrumbContext.Current;
            });
        }

        RunningCrumbContext.Current.ShouldBeNull();
        (await started).ShouldBeSameAs(context);
    }

    private static async Task EnterAndAwait(ICrumbExecutionContext context)
    {
        // The scope is left undisposed on purpose: the end of the method restores the caller's context by itself.
        _ = RunningCrumbContext.Enter(context);
        await Task.Yield();
        RunningCrumbContext.Current.ShouldBeSameAs(context);
    }
}
