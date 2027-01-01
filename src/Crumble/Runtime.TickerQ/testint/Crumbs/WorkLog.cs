using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>What the crumbs of a test did, and how many of them at once.</summary>
public sealed class WorkLog
{
    private readonly TaskCompletionSource _bothMet = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _running;
    private int _mostRunning;
    private int _met;

    public ConcurrentQueue<int> Done { get; } = new();

    public List<int> Collected { get; } = [];

    public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int MostRunning => _mostRunning;

    public async Task DoAsync(int number)
    {
        var running = Interlocked.Increment(ref _running);
        InterlockedMax(ref _mostRunning, running);
        await Task.Delay(5);
        Done.Enqueue(number);
        Interlocked.Decrement(ref _running);
    }

    /// <summary>Waits until a second crumb is here too. Later ones go on at once.</summary>
    public Task Meet()
    {
        if (Interlocked.Increment(ref _met) == 2)
        {
            _bothMet.SetResult();
        }

        return _bothMet.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;

        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
        {
            // another one was faster
        }
    }
}
