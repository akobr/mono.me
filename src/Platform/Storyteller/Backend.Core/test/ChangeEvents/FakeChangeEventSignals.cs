using System.Collections.Concurrent;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Keeps every signalled group; can fail its next calls.
internal sealed class FakeChangeEventSignals : IChangeEventSignals
{
    public ConcurrentQueue<ChangeEventAppendedGroup> Groups { get; } = new();

    public int FailuresLeft { get; set; }

    public Task SignalAsync(ChangeEventAppendedGroup group, CancellationToken cancellationToken = default)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new InvalidOperationException("The delivery queue is not available.");
        }

        Groups.Enqueue(group);
        return Task.CompletedTask;
    }
}
