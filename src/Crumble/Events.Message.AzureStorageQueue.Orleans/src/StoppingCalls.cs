namespace _42.Crumble;

/// <summary>
/// Calls to a storage that does not answer must not take the whole shutdown from a silo, because its other grains need
/// it too. A call that the stop cuts at once is no better: its queue can have hidden messages already that nobody runs.
/// </summary>
internal static class StoppingCalls
{
    /// <summary>How long a call goes on after the stop, or after its own start when that is later.</summary>
    private static readonly TimeSpan TimeAfterStop = TimeSpan.FromSeconds(2);

    public static async Task<T> Limit<T>(this CancellationToken stop, Func<CancellationToken, Task<T>> call)
    {
        using var cut = new CancellationTokenSource();
        await using var stopping = stop.Register(() => cut.CancelAfter(TimeAfterStop));
        return await call(cut.Token);
    }

    /// <summary>Limits the wait for a call to a grain. The grain goes on, and Orleans waits for it when it deactivates the grains.</summary>
    public static async Task Limit(this CancellationToken stop, Task call)
    {
        using var cut = new CancellationTokenSource();
        await using var stopping = stop.Register(() => cut.CancelAfter(TimeAfterStop));
        await call.WaitAsync(cut.Token);
    }
}
