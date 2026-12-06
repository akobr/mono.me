namespace _42.Platform.Storyteller.ChangeEvents;

// What a delivery did with its message (ChangeEventDeliverer), for its logs and tests.
public enum ChangeEventDeliveryOutcome
{
    // The sink is gone: the webhook was deleted or disabled, no longer takes the view, or Event Grid is not configured.
    Dropped = 0,

    // A signal while a retry of the cursor waits: the retry delivers its events.
    RetryPending,

    // A retry whose attempt is not the cursor's: another worker moved on.
    Stale,

    // The cursor is at or past the message's head already.
    UpToDate,

    // The log showed fewer events than the message names (a replica behind): sent again after a short delay.
    Behind,

    // The replica stayed behind for every re-send: a later signal delivers the events.
    BehindGaveUp,

    // Another worker wrote the cursor first: this one stopped.
    Superseded,

    // The events after the cursor are gone: a failed delivery is noted and the cursor moved to the oldest one kept.
    Expired,

    // The page held no event of the webhook's types: the cursor moved over it.
    Skipped,

    Delivered,

    // The receiver answered 410 Gone: the webhook is disabled.
    Disabled,

    // The attempt failed: the page is tried again later.
    RetryScheduled,

    // The last attempt failed: the page counts as a failed delivery and the cursor moved past it.
    Failed,
}
