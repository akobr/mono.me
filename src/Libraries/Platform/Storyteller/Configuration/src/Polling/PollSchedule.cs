namespace _42.Platform.Storyteller.Sdk.Configuring.Polling;

// When the next poll of a loop starts: the provider's timer, the subscriptions and the watches of Hosting's catalogs. It
// is the interval, but sooner while the platform fails for a moment: about 15, 30 and 60 seconds after the first of the
// failures, then the interval again. The steps go by the time since that failure and not by a count, so refreshes that the
// application asks for do not use them up. A retry never comes later than the interval would, and nothing comes before
// the end of a Retry-After.
//
// The steps fit the circuit breaker of the default resilience options: while the first call of every poll fails, it opens
// at the third one, about 30 seconds after the first, and the next poll comes 30 seconds later, when its break is over.
//
// One loop, one schedule. Not thread-safe: the engine uses it under its lock, a polling source on its own loop.
internal sealed class PollSchedule
{
    // The interval of the provider, of the subscriptions and of the watches when the application sets none.
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(2);

    // The longest due time a system timer takes: 0xFFFFFFFE ms, about 49.7 days.
    internal static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // Up to this long after the first failure, wait this long. The waits add up to tries after 15, 30 and 60 seconds, so a
    // worker that waits 60 seconds for its subscriptions gets two more polls in that time, the second after 30 seconds.
    private static readonly (TimeSpan Until, TimeSpan Wait)[] RetrySteps =
    [
        (TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15)),
        (TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30)),
    ];

    private readonly TimeSpan _interval;
    private readonly TimeProvider _timeProvider;
    private readonly Func<double> _nextRandom;

    // A timestamp of the clock's counter, so a change of the system time moves nothing; null while nothing fails.
    private long? _failingSince;

    // interval: longer than zero; a loop without one asks for no delay. nextRandom: uniform in [0, 1), for the jitter.
    public PollSchedule(TimeSpan interval, TimeProvider timeProvider, Func<double> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(nextRandom);

        _interval = interval;
        _timeProvider = timeProvider;
        _nextRandom = nextRandom;
    }

    // The outcome of a run. isTransientFailure: it failed for a reason that may be over soon. Only that is worth an earlier
    // try: a wrong key, a refused credential or a document that does not bind gets the same answer again, so it ends the
    // retries as a success does.
    public void Record(bool isTransientFailure)
    {
        _failingSince = isTransientFailure
            ? _failingSince ?? _timeProvider.GetTimestamp()
            : null;
    }

    // The wait from now to the next poll. pause: what is left of a Retry-After; zero without one.
    public TimeSpan NextDelay(TimeSpan pause)
    {
        var random = _nextRandom();

        // interval × (0.9 + 0.2 × r), so a fleet started together drifts apart.
        var delay = Scale(_interval, 0.9 + (0.2 * random));

        // The end of the other waits is set by something else, an outage or the platform, so their jitter only adds.
        var lengthening = 1 + (0.1 * random);

        if (_failingSince is { } since && FindRetryWait(_timeProvider.GetElapsedTime(since)) is { } wait)
        {
            delay = Min(delay, Scale(wait, lengthening));
        }

        return pause > TimeSpan.Zero ? Max(delay, Outlast(pause, lengthening)) : delay;
    }

    // Waits for the next poll of a loop. findPause: what is left of a Retry-After; asked again when the wait is over, as
    // another read of the application may have got one meanwhile. Throws OperationCanceledException.
    public async Task DelayAsync(Func<TimeSpan> findPause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findPause);

        await Task.Delay(NextDelay(findPause()), _timeProvider, cancellationToken).ConfigureAwait(false);

        while (findPause() is var pause && pause > TimeSpan.Zero)
        {
            await Task.Delay(Outlast(pause, 1 + (0.1 * _nextRandom())), _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    // In whole milliseconds, rounded up: a timer cuts the rest off, and would fire before the end of the pause.
    private static TimeSpan Outlast(TimeSpan pause, double lengthening)
    {
        return TimeSpan.FromMilliseconds(Math.Ceiling(Scale(pause, lengthening).TotalMilliseconds));
    }

    // Capped at the longest due time of a system timer: a throw here would end a loop, or come after a committed startup.
    private static TimeSpan Scale(TimeSpan value, double factor)
    {
        var ticks = value.Ticks * factor;
        return ticks < MaxDelay.Ticks ? TimeSpan.FromTicks((long)ticks) : MaxDelay;
    }

    private static TimeSpan? FindRetryWait(TimeSpan failingFor)
    {
        foreach (var (until, wait) in RetrySteps)
        {
            if (failingFor < until)
            {
                return wait;
            }
        }

        return null;
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right)
    {
        return left < right ? left : right;
    }

    private static TimeSpan Max(TimeSpan left, TimeSpan right)
    {
        return left > right ? left : right;
    }
}
