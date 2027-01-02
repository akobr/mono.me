using System.Threading.Channels;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>Holds the crumbs of a test until the test opens it, and keeps what arrived there and what was reported.</summary>
public sealed class Checkpoint
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<object> _arrivals = Channel.CreateUnbounded<object>();
    private readonly Channel<ContextReport> _reports = Channel.CreateUnbounded<ContextReport>();

    /// <summary>How many crumbs arrived that <see cref="NextArrival"/> has not given yet.</summary>
    public int MoreArrivals => _arrivals.Reader.Count;

    public void Open() => _opened.TrySetResult();

    /// <summary>Called by a crumb: says that it is here with <paramref name="input"/>, and waits.</summary>
    public Task Pass(object input)
    {
        _arrivals.Writer.TryWrite(input);
        return _opened.Task.WaitAsync(Limit);
    }

    public void Report(ContextReport report) => _reports.Writer.TryWrite(report);

    public Task<object> NextArrival() => _arrivals.Reader.ReadAsync().AsTask().WaitAsync(Limit);

    public Task<ContextReport> NextReport() => _reports.Reader.ReadAsync().AsTask().WaitAsync(Limit);
}
