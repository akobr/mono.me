namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class SynchronizedCrumbs
{
    private static readonly ConcurrencyMeter Meter = new();

    public static int MostRunning => Meter.MostRunning;

    [Crumb(IsSingleAndSynchronized = true)]
    public Task Work() => Meter.PassAsync();
}
