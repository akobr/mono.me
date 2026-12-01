namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// Counts the runs of an endpoint: a request that a middleware answered never reached it.
internal sealed class PostCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Increment()
    {
        Interlocked.Increment(ref _count);
    }
}
