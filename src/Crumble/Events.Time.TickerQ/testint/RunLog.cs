using System.Threading.Channels;

namespace _42.Crumble.Events.Time.TickerQ.IntegrationTests;

/// <summary>Keeps the runs of the crumbs, and holds each one until the test opens the gate.</summary>
public sealed class RunLog
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<(DateTime Due, ICrumbExecutionContext Context)> _runs = Channel.CreateUnbounded<(DateTime, ICrumbExecutionContext)>();

    /// <summary>Gets how many runs have begun that <see cref="NextAsync"/> has not given yet.</summary>
    public int More => _runs.Reader.Count;

    public void Open() => _gate.TrySetResult();

    public Task Add(DateTime due, ICrumbExecutionContext context)
    {
        _runs.Writer.TryWrite((due, context));
        return _gate.Task.WaitAsync(Limit);
    }

    public Task<(DateTime Due, ICrumbExecutionContext Context)> NextAsync() => _runs.Reader.ReadAsync().AsTask().WaitAsync(Limit);
}
