namespace _42.Testing.UI.Automation;

// A reviewer could not review: the model declined, or its answer could not be read. The message says which; Usage:
// the tokens the call took anyway, when the model answered.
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

    public RecordingReviewException(string message, ReviewUsage? usage, Exception? innerException = null)
        : base(message, innerException)
    {
        Usage = usage;
    }

    public ReviewUsage? Usage { get; }
}
