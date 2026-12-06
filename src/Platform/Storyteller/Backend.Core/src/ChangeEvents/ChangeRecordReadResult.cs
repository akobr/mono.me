namespace _42.Platform.Storyteller.ChangeEvents;

// The records found, in the order of the ids asked for, and the ids of those that were not.
public sealed record class ChangeRecordReadResult(IReadOnlyList<ChangeRecord> Records, IReadOnlyList<string> MissingIds);
