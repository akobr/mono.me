using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.Orleans.UnitTests;

public class StartContextTests
{
    /// <summary>
    /// A crumb that is called later knows of the event only by its id, and at noon two of them are due. The event must
    /// not stay in the calls that the scheduler makes for itself.
    /// </summary>
    [Fact]
    public async Task A_crumb_starts_with_its_event_and_the_occurrence()
    {
        var events = new List<object>();
        var left = new List<ICrumbExecutionContext?>();
        var scheduler = new TestScheduler("0 12 * * *", "0 * * * *")
        {
            OnStart = async _ =>
            {
                await Task.Yield();
                var context = RunningCrumbContext.Current.ShouldNotBeNull();
                context.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);

                lock (events)
                {
                    events.Add($"{context.Properties[EventKeys.TypePropertyName]} {context.Properties[EventKeys.IdPropertyName]}");
                }
            },
            OnWrite = () =>
            {
                left.Add(RunningCrumbContext.Current);
                return Task.CompletedTask;
            },
        };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        events.ShouldBe(
            ["time 0 12 * * */2026-12-24T12:00:00.0000000Z", "time 0 * * * */2026-12-24T12:00:00.0000000Z"],
            ignoreOrder: true);
        left.ShouldNotBeEmpty();
        left.ShouldAllBe(static context => context == null);
        RunningCrumbContext.Current.ShouldBeNull();
    }
}
