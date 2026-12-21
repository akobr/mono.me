using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Holds calls until all parties of a meeting have arrived, so that crumbs are certainly running at the same time.
/// The silos of the test cluster run in this process, so they share it.
/// </summary>
public static class Rendezvous
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly ConcurrentDictionary<string, Meeting> Meetings = new(StringComparer.Ordinal);

    /// <summary>Waits until <paramref name="parties"/> calls have arrived at <paramref name="name"/>; no name, no wait.</summary>
    public static Task Arrive(string? name, int parties)
    {
        if (name is null)
        {
            return Task.CompletedTask;
        }

        var meeting = Meetings.GetOrAdd(name, static (_, count) => new Meeting(count), parties);
        meeting.Arrive();
        return meeting.AllArrived.WaitAsync(Timeout);
    }

    private sealed class Meeting(int parties)
    {
        private readonly TaskCompletionSource _allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public Task AllArrived => _allArrived.Task;

        public void Arrive()
        {
            if (Interlocked.Increment(ref _arrived) >= parties)
            {
                _allArrived.TrySetResult();
            }
        }
    }
}
