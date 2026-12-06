namespace _42.Platform.Storyteller.ChangeEvents;

// What an append numbered: a range per record with events, in the records' order, and the highest sequence the append
// knows of (at least the last sequence of these records), the head a signal names.
public sealed record class ChangeEventAppendResult
{
    public required IReadOnlyList<ChangeEventRange> Ranges { get; init; }

    public required long Head { get; init; }

    // The records whose segments this append wrote; the others were in the log already.
    public required int AppendedRecords { get; init; }
}
