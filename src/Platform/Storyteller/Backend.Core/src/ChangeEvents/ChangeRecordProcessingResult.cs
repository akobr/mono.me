namespace _42.Platform.Storyteller.ChangeEvents;

// What one processing of change records did: the groups (organization, project, view) appended to their logs, the
// groups that kept failing and were parked (the trigger), and the groups that kept failing in a replay, which the
// replayer parks again; each in the order of the records.
public sealed record class ChangeRecordProcessingResult
{
    public static readonly ChangeRecordProcessingResult Empty = new() { Appended = [], Parked = [] };

    public required IReadOnlyList<ChangeEventAppendedGroup> Appended { get; init; }

    public required IReadOnlyList<ChangeRecordGroup> Parked { get; init; }

    public IReadOnlyList<ChangeRecordGroup> Failed { get; init; } = [];
}
