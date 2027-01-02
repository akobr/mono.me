using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Shouldly;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What the crumbs of <see cref="ScheduledCrumbs"/> did in the clusters that share this log.</summary>
public sealed class ScheduleLog
{
    private readonly ConcurrentQueue<(string Crumb, string Occurrence)> _runs = new();
    private readonly ConcurrentQueue<ICrumbExecutionContext> _contexts = new();
    private TaskCompletionSource? _gate;

    /// <summary>Gets what <see cref="ScheduledCrumbs.Slow"/> waits for.</summary>
    public Task Gate => _gate?.Task ?? Task.CompletedTask;

    /// <summary>Gets the contexts that the runs of <see cref="ScheduledCrumbs.EveryFiveMinutes"/> had.</summary>
    public IReadOnlyCollection<ICrumbExecutionContext> Contexts => _contexts;

    /// <summary>Makes <see cref="ScheduledCrumbs.Slow"/> wait until <see cref="ReleaseSlow"/>.</summary>
    public void HoldSlow() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseSlow() => _gate?.TrySetResult();

    public void AddContext(ICrumbExecutionContext context) => _contexts.Enqueue(context);

    public void Add(string crumb, DateTime occurrence)
    {
        _runs.Enqueue((crumb, occurrence.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Checks the due times of all runs of <paramref name="crumb"/>. It waits for them, because the crumbs can still run
    /// after the tick that has started them, and end in any order.
    /// </summary>
    /// <param name="crumb">The method of the crumb.</param>
    /// <param name="occurrences">The expected due times, in their order.</param>
    /// <returns>A task that fails when the crumb has not run for exactly these times.</returns>
    public async Task ShouldHaveRunAsync(string crumb, params string[] occurrences)
    {
        var waiting = Stopwatch.StartNew();

        while (RunsOf(crumb).Count() < occurrences.Length && waiting.Elapsed < Rendezvous.Timeout)
        {
            await Task.Delay(10);
        }

        RunsOf(crumb).ShouldBe(occurrences);
    }

    public IEnumerable<string> RunsOf(string crumb)
    {
        return _runs.Where(run => run.Crumb == crumb).Select(static run => run.Occurrence).Order(StringComparer.Ordinal);
    }
}
