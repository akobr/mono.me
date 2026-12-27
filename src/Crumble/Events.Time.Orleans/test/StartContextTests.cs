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
        var left = new List<int>();
        var scheduler = new TestScheduler("0 12 * * *", "0 * * * *")
        {
            OnStart = async _ =>
            {
                await Task.Yield();
                var properties = GetProperties();

                lock (events)
                {
                    events.Add($"{properties[EventKeys.TypePropertyName]} {properties[EventKeys.IdPropertyName]}");
                }
            },
            OnWrite = () =>
            {
                left.Add(GetProperties().Count);
                return Task.CompletedTask;
            },
        };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        events.ShouldBe(
            ["time 0 12 * * */2026-12-24T12:00:00.0000000Z", "time 0 * * * */2026-12-24T12:00:00.0000000Z"],
            ignoreOrder: true);
        left.ShouldNotBeEmpty();
        left.ShouldAllBe(static count => count == 0);
        GetProperties().ShouldBeEmpty();

        static IDictionary<string, object> GetProperties() => OrleansCrumbExecutionContext.FromRequestContext().Properties;
    }
}
