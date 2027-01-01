namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs that only their schedule runs, in the tests with a <see cref="SchedulerCluster"/>.</summary>
public class ScheduledCrumbs(ScheduleLog log, ICrumbExecutionContextProvider contextProvider)
{
    [Crumb]
    [TimeEvent("*/5 * * * *")]
    public void EveryFiveMinutes(DateTime occurrence)
    {
        log.AddContext(contextProvider.GetExecutionContext());
        log.Add(nameof(EveryFiveMinutes), occurrence);
    }

    [Crumb]
    [TimeEvent("30 2 * * *", TimeZone = "America/New_York")]
    public void NightlyInNewYork(DateTime occurrence) => log.Add(nameof(NightlyInNewYork), occurrence);

    [Crumb]
    [TimeEvent("0 * * * *")]
    public async Task Slow(DateTime occurrence)
    {
        await log.Gate.WaitAsync(Rendezvous.Timeout);
        log.Add(nameof(Slow), occurrence);
    }
}
