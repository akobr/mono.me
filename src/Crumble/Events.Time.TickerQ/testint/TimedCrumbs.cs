namespace _42.Crumble.Events.Time.TickerQ.IntegrationTests;

/// <summary>Crumbs that only their schedule runs.</summary>
public class TimedCrumbs(RunLog log, ICrumbExecutionContextProvider contextProvider)
{
    [Crumb]
    [TimeEvent("* * * * *")]
    public Task EveryMinute(DateTime due) => log.Add(due, contextProvider.GetExecutionContext());

    [Crumb]
    [TimeEvent("30 2 * * *", TimeZone = "America/New_York")]
    public Task NightlyInNewYork(DateTime due) => log.Add(due, contextProvider.GetExecutionContext());
}
