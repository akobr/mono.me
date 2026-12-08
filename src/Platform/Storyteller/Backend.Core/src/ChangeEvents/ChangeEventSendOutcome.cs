namespace _42.Platform.Storyteller.ChangeEvents;

// How one attempt to hand a page of events to a sink ended, as the delivery decides on it.
public enum ChangeEventSendOutcome
{
    // A 2xx answer: the page is delivered.
    Delivered = 0,

    // 410 Gone: the receiver asks not to be called again, so its webhook is disabled.
    Gone,

    // Any other answer, or a request that failed on the way (the connection, TLS, DNS).
    Failed,

    // No answer within the timeout.
    TimedOut,

    // The host resolved to no public address, which the client does not connect to.
    Refused,
}
