namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class SynchronizedCrumbs
{
    private static int _running;
    private static int _mostRunning;

    public static int MostRunning => _mostRunning;

    [Crumb(IsSingleAndSynchronized = true)]
    public async Task Work()
    {
        var running = Interlocked.Increment(ref _running);
        Interlocked.Exchange(ref _mostRunning, Math.Max(_mostRunning, running));
        await Task.Delay(10);
        Interlocked.Decrement(ref _running);
    }
}
