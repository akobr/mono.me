using System.Globalization;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace _42.Crumble.Testing;

/// <summary>
/// A clock that the test moves, and that knows when the scheduler waits for it. So a test moves it only when the scheduler has
/// ended its look, and waits for no real time. The tests of the scheduler in an application link this file.
/// </summary>
/// <param name="now">The time at first, in UTC.</param>
internal sealed class TestClock(string now) : FakeTimeProvider(Utc(now))
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly Channel<TimeSpan> _pauses = Channel.CreateUnbounded<TimeSpan>();

    public DateTime Now => GetUtcNow().UtcDateTime;

    /// <summary>Gets how long the scheduler waits now.</summary>
    public TimeSpan Pause { get; private set; }

    public static DateTime Utc(string time)
    {
        return DateTime.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    /// <summary>Waits until the scheduler has looked at the clock and waits for its next look.</summary>
    public async Task WaitForPauseAsync() => Pause = await _pauses.Reader.ReadAsync().AsTask().WaitAsync(Limit);

    /// <summary>Lets the pause pass, and waits until the scheduler has looked at the clock again.</summary>
    public Task PassPauseAsync()
    {
        Advance(Pause);
        return WaitForPauseAsync();
    }

    /// <summary>Lets the time pass pause by pause, as it does when nothing goes wrong.</summary>
    /// <param name="time">The end, in UTC.</param>
    public async Task RunUntilAsync(string time)
    {
        var end = Utc(time);

        while (Now + Pause <= end)
        {
            await PassPauseAsync();
        }

        Pause -= end - Now;
        SetUtcNow(end);
    }

    /// <summary>Sets the clock while the timers go on, as somebody who sets it does, or a computer that was suspended.</summary>
    /// <param name="time">The new time, in UTC.</param>
    public void Set(string time) => AdjustTime(Utc(time));

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _pauses.Writer.TryWrite(dueTime);
        return timer;
    }
}
