namespace _42.Platform.Storyteller.ChangeEvents;

// The changes of one committed write in one view, written in the same transactional batch as the write. Immutable: it
// names the changed keys and nothing of their content, and it expires after ChangeEventsOptions.RecordRetentionHours.
public sealed record class ChangeRecord
{
    // chg.{guid}: a version 7 GUID in the N format, so the order of the ids is the order of their creation.
    public required string Id { get; init; }

    public required string Organization { get; init; }

    // The partition the record is stored in (the partition of its change), so a record can be read again by a point read.
    public string? PartitionKey { get; init; }

    public required string Project { get; init; }

    public required string View { get; init; }

    public required DateTimeOffset Time { get; init; }

    public ChangeActor? Actor { get; init; }

    // What caused the inherited changes of the record (the invalidator's records only).
    public ChangeOrigin? Origin { get; init; }

    public required IReadOnlyList<ChangeEntry> Changes { get; init; }
}
