namespace _42.Crumble.Playground.Examples;

public class TimeBasedCrumbs
{
    [TimeAction("* * * * *")] // Every minute
    [Crumb]
    public void EveryMinute(DateTime triggerUtcTime)
    {
        Console.WriteLine($"The crumb of {triggerUtcTime:HH:mm:ss} started at {DateTime.UtcNow:HH:mm:ss.fff} (UTC).");
    }
}
