namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Counts how many calls ran at the same time at most, over all silos: they run in this process.</summary>
internal sealed class ConcurrencyMeter
{
    private int _running;
    private int _mostRunning;

    public int MostRunning => Volatile.Read(ref _mostRunning);

    /// <summary>Counts the caller as running for a moment that is long enough for another call to overlap it.</summary>
    public async Task PassAsync()
    {
        RecordMostRunning(Interlocked.Increment(ref _running));
        await Task.Delay(10);
        Interlocked.Decrement(ref _running);
    }

    /// <summary>Two calls at the same time must not overwrite the higher count with the lower one.</summary>
    private void RecordMostRunning(int running)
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
