namespace _42.Platform.Storyteller.ChangeEvents;

// Sends one page of events to the Event Grid topic of the deployment (spec 424-49, section 9). A failure of the topic is a
// result, never an exception; only a cancellation of the caller throws.
public interface IChangeEventGridSink
{
    Task<ChangeEventSendResult> SendAsync(IReadOnlyList<ChangeCloudEvent> events, CancellationToken cancellationToken = default);
}
