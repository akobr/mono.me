using System.Net.Http.Headers;

namespace _42.Platform.Storyteller.Sdk.Configuring.Polling;

// The latest moment that a Retry-After of the platform named, for the polls that follow. One per settings, so it is shared
// by every transport over them: the reads of all of them are the reads of one caller to the platform. It holds back
// only the polls; a refresh or a read that the application asks for goes out at once. Thread-safe.
internal sealed class RetryAfterPause
{
    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider;

    // The length of the pause, and the timestamp it runs from: a change of the system time moves nothing.
    private TimeSpan _length;
    private long _since;

    public RetryAfterPause(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
    }

    // What is left of the pause; zero without one.
    public TimeSpan Remaining
    {
        get
        {
            lock (_lock)
            {
                return RemainingAt(_timeProvider.GetTimestamp());
            }
        }
    }

    // A shorter pause does not end a longer one that an earlier answer asked for.
    public void Record(RetryConditionHeaderValue? retryAfter)
    {
        if (LengthOf(retryAfter) is not { } length || length <= TimeSpan.Zero)
        {
            return;
        }

        lock (_lock)
        {
            var now = _timeProvider.GetTimestamp();

            if (length > RemainingAt(now))
            {
                _length = length;
                _since = now;
            }
        }
    }

    // Seconds from now, or a date by the platform's clock, read by this process's.
    private TimeSpan? LengthOf(RetryConditionHeaderValue? retryAfter)
    {
        return retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - _timeProvider.GetUtcNow() : null);
    }

    private TimeSpan RemainingAt(long now)
    {
        var remaining = _length - _timeProvider.GetElapsedTime(_since, now);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
