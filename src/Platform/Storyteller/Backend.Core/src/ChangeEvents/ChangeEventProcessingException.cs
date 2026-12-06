namespace _42.Platform.Storyteller.ChangeEvents;

// A failure of the processing of change records that must reach the host: the batch of the trigger or the parked
// message is then delivered again. Not a StorytellerException on purpose, as the exception middleware completes a
// non-HTTP invocation that failed with one of those.
public sealed class ChangeEventProcessingException : Exception
{
    public ChangeEventProcessingException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
