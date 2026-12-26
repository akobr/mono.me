using Microsoft.Extensions.Time.Testing;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;

// A fake time that skips every wait: a Task.Delay on it ends at once, its time has passed, and Waits has it. A test needs no
// background loop that advances the time, and never waits for real.
internal sealed class SkippingTimeProvider : FakeTimeProvider
{
    private readonly List<TimeSpan> waits = [];

    // The waits so far, in their order.
    public IReadOnlyList<TimeSpan> Waits => waits;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        waits.Add(dueTime);
        Advance(dueTime);
        return timer;
    }
}
