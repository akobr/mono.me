namespace _42.Platform.Storyteller.ChangeEvents;

// The records of one view that were appended to its log, in their order, and what the append numbered.
public sealed record class ChangeEventAppendedGroup(
    string Organization,
    string Project,
    string View,
    IReadOnlyList<ChangeRecord> Records,
    ChangeEventAppendResult Append);
