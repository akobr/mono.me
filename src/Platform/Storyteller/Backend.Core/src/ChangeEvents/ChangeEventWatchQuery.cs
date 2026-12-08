namespace _42.Platform.Storyteller.ChangeEvents;

// One read of a watch: the events of a view after a sequence that the caller may see.
public sealed record class ChangeEventWatchQuery
{
    public required string Organization { get; init; }

    public required string Project { get; init; }

    public required string View { get; init; }

    // The sequence of the last event the watch considered; the read starts after it.
    public required long After { get; init; }

    // The types the caller asked for, restricted to the kinds it may read.
    public required ChangeEventTypeFilter Types { get; init; }

    // Whether the caller may see an event its types take (a machine restricted to an annotation sees only the events
    // of that annotation and its descendants); null: every one.
    public Func<ChangeCloudEvent, bool>? IsVisible { get; init; }

    // The consistency token of an earlier read of the same log, so this read sees at least what that one saw.
    public string? ConsistencyToken { get; init; }
}
