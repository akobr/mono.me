namespace _42.Testing.UI.Automation;

// A reviewer could not review: the model declined, or its answer could not be read. The message says which.
public sealed class RecordingReviewException : Exception
{
    public RecordingReviewException(string message)
        : base(message)
    {
    }

    public RecordingReviewException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
