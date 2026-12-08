using System.Collections.Concurrent;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Keeps what was parked, with the delay of each message; can refuse to park.
internal sealed class FakeChangeRecordParking : IChangeRecordParking
{
    public ConcurrentQueue<(ChangeRecordParkedMessage Message, TimeSpan Delay)> Messages { get; } = new();

    // The organization, partition and ids of every message, in their order.
    public IReadOnlyList<(string Organization, string PartitionKey, IReadOnlyList<string> RecordIds)> Parked
        => Messages.Select(parked => (parked.Message.Organization, parked.Message.PartitionKey, parked.Message.RecordIds)).ToList();

    public bool Fails { get; set; }

    public Task ParkAsync(ChangeRecordParkedMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new InvalidOperationException("The parking queue is not available.");
        }

        Messages.Enqueue((message, delay));
        return Task.CompletedTask;
    }
}
