using Orleans.Runtime;
using Orleans.Timers;

namespace _42.Crumble.Testing;

/// <summary>The timer of a grain, which runs only when the test says so. The tests of the events link this file.</summary>
internal sealed class TestTimers : ITimerRegistry
{
    private Timer? _timer;

    public bool IsDue => _timer?.IsDue == true;

    public void Clear() => _timer = null;

    public Task RunAsync()
    {
        var timer = _timer ?? throw new InvalidOperationException("The grain has no timer.");
        return timer.RunAsync();
    }

    public IGrainTimer RegisterGrainTimer<TState>(IGrainContext grainContext, Func<TState, CancellationToken, Task> callback, TState state, GrainTimerCreationOptions options)
    {
        if (_timer is { IsDisposed: false })
        {
            throw new InvalidOperationException("The grain has a timer already.");
        }

        if (!options.KeepAlive)
        {
            throw new InvalidOperationException("Orleans can end the activation between two turns of this timer.");
        }

        return _timer = new Timer(() => callback(state, CancellationToken.None)) { IsDue = options.DueTime == TimeSpan.Zero };
    }

    public IDisposable RegisterTimer(IGrainContext grainContext, Func<object?, Task> callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        throw new NotSupportedException();
    }

    private sealed class Timer(Func<Task> callback) : IGrainTimer
    {
        public bool IsDue { get; set; }

        public bool IsDisposed { get; private set; }

        public Task RunAsync()
        {
            if (!IsDue)
            {
                throw new InvalidOperationException("The timer of the grain is not due.");
            }

            IsDue = false;
            return callback();
        }

        public void Change(TimeSpan dueTime, TimeSpan period)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            IsDue = dueTime == TimeSpan.Zero;
        }

        public void Dispose()
        {
            IsDisposed = true;
            IsDue = false;
        }
    }
}
