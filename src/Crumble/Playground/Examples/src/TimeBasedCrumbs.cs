namespace _42.Crumble.Playground.Examples;

public class TimeBasedCrumbs
{
    [TimeEvent("* * * * *")] // Every minute
    [Crumb]
    public void EveryMinute(DateTime eventUtcTime)
    {
        Console.WriteLine($"The crumb of {eventUtcTime:HH:mm:ss} started at {DateTime.UtcNow:HH:mm:ss.fff} (UTC).");
    }
}
