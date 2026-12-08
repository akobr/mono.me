namespace _42.Platform.Storyteller.ChangeEvents;

// What follows the append of a group to its view's log: the signals of the deliveries (webhooks, Event Grid, spec
// 424-49 section 8.4), which name the view and the head and carry no events. Called on every processing of a group, also
// when its segments were in the log already, so a retry after a lost signal still delivers. A failure fails the group,
// which is then tried again. The default (NoChangeEventSignals) sends none; AddChangeEventDeliveries puts
// ChangeEventDeliverySignals in its place.
public interface IChangeEventSignals
{
    Task SignalAsync(ChangeEventAppendedGroup group, CancellationToken cancellationToken = default);
}
