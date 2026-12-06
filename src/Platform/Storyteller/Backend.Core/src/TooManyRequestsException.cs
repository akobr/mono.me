namespace _42.Platform.Storyteller;

// The caller asks for more at once than the service takes, such as too many waiting watches of a project. The API
// answers it with 429 and Retry-After.
public sealed class TooManyRequestsException(string message, string errorCode, TimeSpan? retryAfter = null)
    : StorytellerException(message, errorCode)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
