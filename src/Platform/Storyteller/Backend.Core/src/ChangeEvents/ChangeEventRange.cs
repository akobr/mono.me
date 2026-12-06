namespace _42.Platform.Storyteller.ChangeEvents;

// The numbers of one record's events in its view's log, both ends included.
public sealed record class ChangeEventRange(string RecordId, long FirstSequence, long LastSequence)
{
    public long Count => LastSequence - FirstSequence + 1;
}
