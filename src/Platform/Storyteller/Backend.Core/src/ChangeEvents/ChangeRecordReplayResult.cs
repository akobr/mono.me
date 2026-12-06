namespace _42.Platform.Storyteller.ChangeEvents;

// What one replay of a parked message did: the records appended, the ids that are gone, and the message of the records
// that failed again, parked for a replay after Delay (null when nothing failed).
public sealed record class ChangeRecordReplayResult
{
    public required int Replayed { get; init; }

    public required IReadOnlyList<string> MissingIds { get; init; }

    public ChangeRecordParkedMessage? ParkedAgain { get; init; }

    public TimeSpan? Delay { get; init; }
}
