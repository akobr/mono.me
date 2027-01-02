namespace _42.Crumble;

/// <summary>
/// The calls of this process that have a job, and the order of those that do not run at once: under one context key a
/// synchronised crumb runs once at a time, and of another one that was only started not more than a limit. They get their turn in
/// the order in which they were made.
/// </summary>
/// <param name="maxRunningStarts">How many starts of a crumb run at the same time under one context key.</param>
internal sealed class CrumbCalls(int maxRunningStarts)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, CrumbCall> _calls = [];
    private readonly Dictionary<(string CrumbKey, string ContextKey), CrumbLane> _lanes = [];
    private TaskCompletionSource? _allRemoved;
    private volatile bool _isStopping;
    private bool _eventsSettle;
    private bool _isStopped;

    /// <summary>Whether only the crumbs that still run can call others, and maybe the events, or nobody any more.</summary>
    public bool IsStopping => _isStopping;

    /// <summary>Adds a call. One that may have to wait takes its place in the order now, any other one gets its turn at once.</summary>
    /// <exception cref="InvalidOperationException">
    /// The call would wait for a crumb that waits for it, or it comes too late: once the stop has begun, only the crumbs that
    /// still run can call others.
    /// </exception>
    public void Add(CrumbCall call)
    {
        lock (_lock)
        {
            if (_isStopped || (_isStopping && CrumbCall.Current is null && !IsOfSettlingEvent()))
            {
                throw new InvalidOperationException($"The crumb '{call.CrumbKey}' cannot run any more, because the application stops.");
            }

            if (call.Crumb.IsSingleAndSynchronized)
            {
                EnterLane(call, capacity: 1);
            }
            else if (!call.IsAwaited)
            {
                EnterLane(call, maxRunningStarts);
            }
            else
            {
                // a crumb waits for it, so a limit could make both wait forever
                call.GiveTurn();
            }

            _calls.Add(call.Id, call);
        }
    }

    /// <summary>Gives a call until it is removed.</summary>
    public CrumbCall? Find(Guid id)
    {
        lock (_lock)
        {
            return _calls.GetValueOrDefault(id);
        }
    }

    /// <summary>Takes a call to run its crumb.</summary>
    /// <returns><see langword="false"/> when its job has started before, or when it was taken back.</returns>
    public bool TryBegin(CrumbCall call)
    {
        lock (_lock)
        {
            if (call.HasJob || call.IsEnded)
            {
                return false;
            }

            call.HasJob = true;
            return true;
        }
    }

    /// <summary>Takes a call back whose job could not be added.</summary>
    /// <returns><see langword="false"/> when its job has started all the same.</returns>
    public bool TryTakeBack(CrumbCall call)
    {
        lock (_lock)
        {
            if (call.HasJob)
            {
                return false;
            }

            LeaveLane(call);
            return true;
        }
    }

    /// <summary>Ends a call whose crumb has ended, and gives the turn to the next one. Its job is still there.</summary>
    public void End(CrumbCall call)
    {
        lock (_lock)
        {
            LeaveLane(call);
        }
    }

    /// <summary>Removes a call whose job has been deleted.</summary>
    public void Remove(Guid id)
    {
        lock (_lock)
        {
            if (_calls.Remove(id) && _calls.Count == 0)
            {
                _allRemoved?.TrySetResult();
                _allRemoved = null;
            }
        }
    }

    /// <summary>Takes calls only of the crumbs that run and of the events, until <see cref="StopAsync"/> begins.</summary>
    public void BeginStop()
    {
        lock (_lock)
        {
            _isStopping = true;
            _eventsSettle = true;
        }
    }

    /// <summary>Takes calls only of the crumbs that run, waits for the end of all, and takes none then.</summary>
    /// <returns>How many have not ended when <paramref name="cancellationToken"/> ends the wait. None that waits begins then.</returns>
    public async Task<int> StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _isStopping = true;
            _eventsSettle = false;
        }

        try
        {
            await WaitForAll(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // the time is over
        }

        lock (_lock)
        {
            _isStopped = true;
            return _calls.Count;
        }
    }

    /// <summary>
    /// An event starts its crumbs under a context that has its name. Other code outside of a crumb can have a context too, for
    /// its key. What a crumb of an event has left running keeps the name, so its calls are taken as well.
    /// </summary>
    private bool IsOfSettlingEvent()
    {
        return _eventsSettle && RunningCrumbContext.Current?.Properties.ContainsKey(EventKeys.TypePropertyName) == true;
    }

    /// <summary>Waits until no call is left.</summary>
    private async Task WaitForAll(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task allRemoved;

            lock (_lock)
            {
                if (_calls.Count == 0)
                {
                    return;
                }

                _allRemoved ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                allRemoved = _allRemoved.Task;
            }

            await allRemoved.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Whether <paramref name="lane"/> moves on only when the crumb has ended that makes <paramref name="call"/>, or one that
    /// waits for this crumb.
    /// </summary>
    private static bool WouldWaitForItself(CrumbCall call, CrumbLane lane)
    {
        if (call.Caller is not { IsEnded: false })
        {
            return false;
        }

        var visited = new HashSet<CrumbLane>();
        var next = new Stack<CrumbLane>([lane]);

        while (next.TryPop(out var current))
        {
            if (!visited.Add(current))
            {
                continue;
            }

            foreach (var running in current.First)
            {
                if (call.IsNeededBy(running))
                {
                    return true;
                }

                foreach (var waiting in running.WaitingCalls.Where(waiting => waiting.IsNeededBy(running)))
                {
                    next.Push(waiting.Lane!);
                }
            }
        }

        return false;
    }

    private void EnterLane(CrumbCall call, int capacity)
    {
        var key = (call.CrumbKey, call.ContextKey);

        if (!_lanes.TryGetValue(key, out var lane))
        {
            _lanes.Add(key, lane = new CrumbLane(call.CrumbKey, call.ContextKey, capacity));
        }

        if (lane.HasPlace)
        {
            call.GiveTurn();
        }
        else
        {
            if (WouldWaitForItself(call, lane))
            {
                throw new InvalidOperationException(
                    $"The crumb '{call.CrumbKey}' runs once at a time under the context key '{call.ContextKey}', and the run before this one waits for the end of the crumb '{call.Caller!.CrumbKey}', which makes this call. "
                    + $"They would wait for each other forever. Start the crumb with {nameof(IFlowClient.StartCrumbAsync)}, which does not wait for its end.");
            }

            for (var caller = call.Caller; caller is { IsEnded: false }; caller = caller.Caller)
            {
                caller.WaitingCalls.Add(call);
            }
        }

        lane.Calls.AddLast(call);
        call.Lane = lane;
    }

    private void LeaveLane(CrumbCall call)
    {
        call.End();

        if (call.Lane is not { } lane)
        {
            return;
        }

        call.Lane = null;
        StopWaiting(call);
        lane.Calls.Remove(call);

        // all before it have their turn already
        if (!_isStopped && lane.LastOfFirst is { } next)
        {
            StopWaiting(next);
            next.GiveTurn();
        }

        if (lane.Calls.Count == 0)
        {
            _lanes.Remove((lane.CrumbKey, lane.ContextKey));
        }
    }

    private static void StopWaiting(CrumbCall call)
    {
        for (var caller = call.Caller; caller is not null; caller = caller.Caller)
        {
            caller.WaitingCalls.Remove(call);
        }
    }
}
