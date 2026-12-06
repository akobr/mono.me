namespace _42.Platform.Storyteller.ChangeEvents;

// The queue of the deliveries (ChangeEventNames.DeliveryQueue): the signals of the processor, the retries of failed pages
// and the next pages of a delivery. Holds references only; the events stay in the views' logs.
public interface IChangeEventDeliveryQueue
{
    // The message is delivered after delay (zero: at once). Throws when it could not be sent; the caller then fails, so
    // its own group or message is tried again.
    Task SendAsync(ChangeEventDeliveryMessage message, TimeSpan delay, CancellationToken cancellationToken = default);
}
