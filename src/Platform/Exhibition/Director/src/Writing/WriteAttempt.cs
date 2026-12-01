namespace _42.Platform.Exhibition.Director.Writing;

// One attempt of a write: what was sent and what came back. Of the platform's answer it keeps the status, the
// ErrorCode, the Message (followed by the first error of a schema that refused the write) and the version of a
// configuration, and nothing else.
internal sealed record WriteAttempt(
    WriteVerdict Verdict,
    WriteRequestView Request,
    int Status,
    string? Code,
    string? Message,
    long? Version,
    DateTimeOffset At,
    TimeSpan Duration)
{
    // The status of an attempt that got no answer.
    public const int NoAnswer = 0;

    // The codes of an attempt without an answer; the platform has none for them.
    public const string TimeoutCode = "Timeout";
    public const string UnreachableCode = "Unreachable";
    public const string FailedCode = "Failed";

    // When the answer came, by the clock that measured the attempt. A wait after it counts from here.
    public DateTimeOffset EndedAt => At + Duration;
}
