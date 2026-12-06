using System;

namespace _42.Platform.Storyteller;

// The last delivery attempt of a webhook that failed.
public record class WebhookFailure
{
    public required DateTimeOffset At { get; init; }

    // The HTTP status the receiver answered; null when no answer came (a timeout, a refused or blocked address).
    public int? Status { get; init; }

    // What went wrong, without the URL.
    public required string Message { get; init; }
}
