using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Keeps every page sent to the topic; answers the queued results in order, then delivered.
internal sealed class FakeChangeEventGridSink : IChangeEventGridSink
{
    public List<IReadOnlyList<ChangeCloudEvent>> Pages { get; } = [];

    public Queue<ChangeEventSendResult> Results { get; } = new();

    public ChangeEventSendResult? Always { get; set; }

    public Task<ChangeEventSendResult> SendAsync(IReadOnlyList<ChangeCloudEvent> events, CancellationToken cancellationToken = default)
    {
        Pages.Add(events);
        return Task.FromResult(Always ?? (Results.TryDequeue(out var result) ? result : ChangeEventSendResult.Delivered(200)));
    }
}
