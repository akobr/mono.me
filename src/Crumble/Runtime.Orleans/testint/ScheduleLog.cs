using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What the crumbs of <see cref="ScheduledCrumbs"/> did in the clusters that share this log.</summary>
public sealed class ScheduleLog
{
    private readonly ConcurrentQueue<(string Crumb, string Occurrence)> _runs = new();

    /// <summary>Gets or sets what <see cref="ScheduledCrumbs.Slow"/> waits for.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    public void Add(string crumb, DateTime occurrence)
    {
        _runs.Enqueue((crumb, occurrence.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Waits until <paramref name="crumb"/> has run for <paramref name="last"/>: a crumb can still be running after the
    /// tick that has started it.
    /// </summary>
    /// <param name="crumb">The method of the crumb.</param>
    /// <param name="last">The due time of the run to wait for.</param>
    /// <returns>The due times of all runs of the crumb, in their order.</returns>
    public async Task<IEnumerable<string>> RunsUntil(string crumb, string last)
    {
        var waiting = Stopwatch.StartNew();

        while (!_runs.Contains((crumb, last)) && waiting.Elapsed < Rendezvous.Timeout)
        {
            await Task.Delay(10);
        }

        return RunsOf(crumb);
    }

    public IEnumerable<string> RunsOf(string crumb)
    {
        return _runs.Where(run => run.Crumb == crumb).Select(static run => run.Occurrence).Order(StringComparer.Ordinal);
    }
}
