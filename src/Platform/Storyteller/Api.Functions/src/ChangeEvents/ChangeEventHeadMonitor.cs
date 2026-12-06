using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The heads of the views this instance's watches wait on (spec 424-49, section 7). One poller per view reads the head
// every WatchPollIntervalMilliseconds while anyone waits on the view, and every poll wakes all of its waiters, so N
// watchers of a view cost one head read per interval. The poller stops with the view's last waiter. Its time comes from
// the TimeProvider, so tests drive it.
public sealed class ChangeEventHeadMonitor : IDisposable
{
    private readonly IChangeEventLog _log;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChangeEventHeadMonitor> _logger;
    private readonly TimeSpan _interval;
    private readonly object _gate = new();
    private readonly Dictionary<(string Organization, string Project, string View), ViewWatch> _views = [];
    private long _polls;
    private bool _disposed;

    public ChangeEventHeadMonitor(
        IChangeEventLog log,
        IOptions<ChangeEventsOptions> options,
        TimeProvider? timeProvider = null,
        ILogger<ChangeEventHeadMonitor>? logger = null)
    {
        _log = log;
        _interval = TimeSpan.FromMilliseconds(options.Value.WatchPollIntervalMilliseconds);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ChangeEventHeadMonitor>.Instance;
    }

    // The views polled now.
    public int WatchedViews
    {
        get
        {
            lock (_gate)
            {
                return _views.Count;
            }
        }
    }

    // Waits for a poll newer than afterPoll whose head is above after, and returns it. With afterPoll 0, a poll the
    // monitor made before the call counts too: a change between the caller's read and its wait is not missed, and a
    // caller that read after a poll passes that poll's number, so it is woken by the next one only. Ends by the
    // cancellation token only; the caller links its deadline to it.
    public async Task<ChangeEventHeadObservation> WaitAsync(
        string organization,
        string project,
        string view,
        long after,
        long afterPoll,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var key = (organization, project, view);
        ViewWatch watch;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_views.TryGetValue(key, out var existing))
            {
                existing = new ViewWatch();
                _views.Add(key, existing);
                _ = PollAsync(key, existing);
            }

            watch = existing;
            watch.Waiters++;
        }

        try
        {
            while (true)
            {
                ChangeEventHeadObservation? current;
                Task signal;

                lock (_gate)
                {
                    current = watch.Current;
                    signal = watch.Signal.Task;
                }

                if (current is not null && current.Poll > afterPoll && current.LastSequence > after)
                {
                    return current;
                }

                await signal.WaitAsync(cancellationToken);
            }
        }
        finally
        {
            var isLast = false;

            lock (_gate)
            {
                watch.Waiters--;

                if (watch.Waiters == 0)
                {
                    isLast = true;

                    if (_views.TryGetValue(key, out var registered) && ReferenceEquals(registered, watch))
                    {
                        _views.Remove(key);
                    }
                }
            }

            // outside the lock: the poller's delay may go on synchronously when it is cancelled
            if (isLast)
            {
                watch.Stop.Cancel();
            }
        }
    }

    public void Dispose()
    {
        List<ViewWatch> watches;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            watches = [.. _views.Values];
            _views.Clear();
        }

        foreach (var watch in watches)
        {
            watch.Stop.Cancel();
        }
    }

    private async Task PollAsync((string Organization, string Project, string View) key, ViewWatch watch)
    {
        var stop = watch.Stop.Token;
        string? consistencyToken = null;

        // The poller belongs to no request, so it does not resume on a captured context: it goes on where its delay ends
        // (on the timer's thread), which also lets a test clock drive it.
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(_interval, _timeProvider, stop).ConfigureAwait(false);
                ChangeEventHead head;

                try
                {
                    head = await _log.GetHeadAsync(key.Organization, key.Project, key.View, consistencyToken, stop).ConfigureAwait(false);
                }
                catch (Exception exception) when (!stop.IsCancellationRequested)
                {
                    // the waiters keep waiting until their deadline; the next poll tries again
                    _logger.LogWarning(exception, "The head of the change events of {Organization}/{Project}/{View} could not be read.", key.Organization, key.Project, key.View);
                    continue;
                }

                consistencyToken = head.ConsistencyToken ?? consistencyToken;
                TaskCompletionSource signal;

                lock (_gate)
                {
                    watch.Current = new ChangeEventHeadObservation(head.LastSequence, consistencyToken, ++_polls);
                    signal = watch.Signal;
                    watch.Signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                signal.TrySetResult();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // the view's last waiter left, or the monitor was disposed
        }
    }

    // The waiters of one view and what its poller saw last. Its stop source has neither a timer nor a parent, so it
    // holds nothing to dispose.
    private sealed class ViewWatch
    {
        public int Waiters { get; set; }

        public ChangeEventHeadObservation? Current { get; set; }

        public TaskCompletionSource Signal { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenSource Stop { get; } = new();
    }
}
