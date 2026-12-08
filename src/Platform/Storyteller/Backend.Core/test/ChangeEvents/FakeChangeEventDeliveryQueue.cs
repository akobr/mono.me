using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Keeps every message sent with its delay; can fail its next sends.
internal sealed class FakeChangeEventDeliveryQueue : IChangeEventDeliveryQueue
{
    public List<(ChangeEventDeliveryMessage Message, TimeSpan Delay)> Sent { get; } = [];

    public int FailuresLeft { get; set; }

    public Task SendAsync(ChangeEventDeliveryMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new InvalidOperationException("The delivery queue is not available.");
        }

        // what the queue keeps is the JSON of the message
        ChangeEventDeliveryMessage.TryParse(message.ToJson(), out var parsed).ShouldBeTrue(message.ToJson());
        Sent.Add((parsed!, delay));
        return Task.CompletedTask;
    }

    // Takes the messages sent so far, so a test can run them next.
    public IReadOnlyList<(ChangeEventDeliveryMessage Message, TimeSpan Delay)> Take()
    {
        var sent = Sent.ToList();
        Sent.Clear();
        return sent;
    }
}
