using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>A clock that moves only when the test says so, and tells when a polling waits for it.</summary>
internal sealed class TestClock : FakeTimeProvider
{
    private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);

        if (dueTime != VolumeSweeper.StorageTimeout)
        {
            _waits.Writer.TryWrite(dueTime);
        }

        return timer;
    }

    /// <summary>Waits until a polling has done all that it can do now.</summary>
    /// <returns>The time that it waits for.</returns>
    public async Task<TimeSpan> NextWaitAsync()
    {
        return await _waits.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
    }

    /// <summary>Forgets the waits that no test has asked for, before an application starts again.</summary>
    public void ForgetWaits()
    {
        while (_waits.Reader.TryRead(out _))
        {
            // no operation
        }
    }
}
