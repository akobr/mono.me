namespace _42.Platform.Storyteller.ChangeEvents;

// The records of one view in the order they came, the unit the processor appends, retries and parks.
public sealed record class ChangeRecordGroup(string Organization, string Project, string View, IReadOnlyList<ChangeRecord> Records)
{
    public override string ToString() => $"{Organization}/{Project}/{View}";
}
