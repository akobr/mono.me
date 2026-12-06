namespace _42.Platform.Storyteller.ChangeEvents;

// The result of one attempt: the outcome, the HTTP status when an answer came, and what happened in words that name the
// host at most, never the URL (the API shows it as the webhook's LastFailure).
public sealed record class ChangeEventSendResult(ChangeEventSendOutcome Outcome, int? Status, string Message)
{
    public bool IsDelivered => Outcome == ChangeEventSendOutcome.Delivered;

    public static ChangeEventSendResult Delivered(int? status = null) => new(ChangeEventSendOutcome.Delivered, status, "Delivered.");
}
