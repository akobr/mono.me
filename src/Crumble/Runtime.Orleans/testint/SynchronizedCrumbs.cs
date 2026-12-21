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
        RecordMostRunning(running);
        await Task.Delay(10);
        Interlocked.Decrement(ref _running);
    }

    /// <summary>Two calls at the same time must not overwrite the higher count with the lower one.</summary>
    private static void RecordMostRunning(int running)
    {
        var known = Volatile.Read(ref _mostRunning);

        while (running > known)
        {
            var current = Interlocked.CompareExchange(ref _mostRunning, running, known);

            if (current == known)
            {
                return;
            }

            known = current;
        }
    }
}
