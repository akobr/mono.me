using _42.Platform.Exhibition.Director.Writing;

namespace _42.Platform.Exhibition.Director.Staging;

// The record of a write of a run: what was sent and what came back at the last attempt, how long that took, how
// many attempts there were, and the version of a configuration that the answer names.
public sealed record WriteRecordView(WriteRequestView Request, WriteResponseView Response, long DurationMs, int Attempts, long? Version, DateTimeOffset At)
{
    // withMessage: only the 409 of a Refused step shows the platform's own words.
    internal static WriteRecordView From(WriteAttempt attempt, int attempts, bool withMessage)
    {
        return new WriteRecordView(
            attempt.Request,
            new WriteResponseView(attempt.Status, attempt.Code, withMessage ? attempt.Message : null),
            (long)Math.Round(attempt.Duration.TotalMilliseconds),
            attempts,
            attempt.Version,
            attempt.At);
    }
}
