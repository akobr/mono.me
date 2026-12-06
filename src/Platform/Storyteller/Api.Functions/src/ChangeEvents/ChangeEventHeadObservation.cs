namespace _42.Platform.Storyteller.Api.ChangeEvents;

// One poll of a view's head by the instance's head monitor: the last sequence of the log, the consistency token of the
// read (a later read of the log passes it to see at least what the poll saw), and the number of the poll, which grows
// with every poll of the monitor.
public sealed record class ChangeEventHeadObservation(long LastSequence, string? ConsistencyToken, long Poll);
