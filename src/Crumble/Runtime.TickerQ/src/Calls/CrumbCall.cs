namespace _42.Crumble;

/// <summary>A call or a start of a crumb, from the moment it is made until the crumb has ended.</summary>
internal sealed class CrumbCall
{
    private static readonly AsyncLocal<CrumbCall?> Running = new();

    private readonly TaskCompletionSource<object?>? _result;
    private readonly TaskCompletionSource _turn = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="id">The id of the run, and of its job.</param>
    /// <param name="crumbKey">The key of the crumb.</param>
    /// <param name="crumb">The crumb.</param>
    /// <param name="request">The request of its job.</param>
    /// <param name="inputType">The type of the input in the request, which can derive from the one that the crumb declares.</param>
    /// <param name="isAwaited">Whether its caller waits for the end of the crumb.</param>
    /// <param name="wantsOutput">Whether its caller wants the output of the crumb.</param>
    public CrumbCall(Guid id, string crumbKey, TickerQCrumb crumb, CrumbJobRequest request, Type? inputType, bool isAwaited, bool wantsOutput)
    {
        Id = id;
        CrumbKey = crumbKey;
        Crumb = crumb;
        Request = request;
        InputType = inputType;
        WantsOutput = wantsOutput;

        if (isAwaited)
        {
            _result = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Caller = Current;
        }
    }

    /// <summary>The call of the crumb that runs in this flow, or <see langword="null"/> outside of one and after its end.</summary>
    public static CrumbCall? Current => Running.Value is { IsEnded: false } call ? call : null;

    public Guid Id { get; }

    public string CrumbKey { get; }

    public TickerQCrumb Crumb { get; }

    /// <summary>
    /// The request of its job. The crumb runs with this one, not with the one in the store: when the store could not be read, the
    /// caller would wait for ever.
    /// </summary>
    public CrumbJobRequest Request { get; }

    public Type? InputType { get; }

    public bool WantsOutput { get; }

    /// <summary>Ends the wait for the turn. After it the crumb does not begin, but one that has begun goes on.</summary>
    public CancellationToken TurnLimit { get; init; }

    /// <summary>The key that the crumb runs under.</summary>
    public string ContextKey => Request.ContextKey;

    /// <summary>The call of the crumb that waits for this one, or <see langword="null"/> when no crumb does.</summary>
    public CrumbCall? Caller { get; }

    /// <summary>Whether its caller waits for the end of the crumb.</summary>
    public bool IsAwaited => _result is not null;

    /// <summary>The lane in which the call has its place, when it does not run at once in any case.</summary>
    public CrumbLane? Lane { get; set; }

    /// <summary>The calls that wait for their turn and were made by this crumb, or by one that it waits for.</summary>
    public HashSet<CrumbCall> WaitingCalls { get; } = [];

    /// <summary>Whether TickerQ has started the job.</summary>
    public bool HasJob { get; set; }

    public bool IsEnded { get; private set; }

    /// <summary>Ends when the crumb can run.</summary>
    public Task Turn => _turn.Task;

    /// <summary>The output of the crumb, or its failure. Only for a call whose caller waits.</summary>
    public Task<object?> Result => _result?.Task ?? throw new InvalidOperationException("Nobody waits for a crumb that was only started.");

    /// <summary>
    /// Whether <paramref name="caller"/> waits for this call, directly or by other crumbs. It does not when one of them has ended
    /// without waiting for what it has called.
    /// </summary>
    public bool IsNeededBy(CrumbCall caller)
    {
        for (var current = Caller; current is { IsEnded: false }; current = current.Caller)
        {
            if (current == caller)
            {
                return true;
            }
        }

        return false;
    }

    public void GiveTurn() => _turn.TrySetResult();

    /// <summary>Marks the crumb as ended. What it has started and not waited for is no longer a part of it.</summary>
    public void End() => IsEnded = true;

    public void Complete(object? output) => _result?.TrySetResult(output);

    public void Fail(Exception failure) => _result?.TrySetException(failure);

    /// <summary>Makes this call the one that runs in the current flow. It lasts until the calling async method returns.</summary>
    public void Enter() => Running.Value = this;
}
