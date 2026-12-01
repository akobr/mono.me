namespace _42.Platform.Exhibition.Apps.Shared;

// A read of the platform that failed with nothing cached to answer from. An endpoint turns it into the problem
// 503 PlatformUnavailable with the failure's fixed text.
internal sealed class PlatformUnavailableException : Exception
{
    public PlatformUnavailableException(PlatformFailure failure)
        : base(failure.Message)
    {
        Failure = failure;
    }

    public PlatformFailure Failure { get; }
}
