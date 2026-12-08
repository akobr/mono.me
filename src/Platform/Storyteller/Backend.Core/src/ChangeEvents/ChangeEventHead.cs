namespace _42.Platform.Storyteller.ChangeEvents;

// The last sequence of a view's log (0 when it has no events) and the consistency token of its read.
public sealed record class ChangeEventHead(long LastSequence, string? ConsistencyToken);
