using System.Collections.Concurrent;

namespace _42.Platform.Storyteller.KeyValues.Usage;

// Counts operations in memory; the flush writes them to the day documents.
public interface IKeyValueUsageRecorder
{
    void Add(string organization, string project, string meter, long count = 1);

    // Takes the counts recorded so far.
    IReadOnlyList<KeyValueUsageIncrement> Drain();

    // Puts back the counts of a flush that failed, keeping when each was first recorded, so a flush that keeps failing
    // never makes them look newer than the target they were recorded for.
    void Return(KeyValueUsageIncrement increment)
    {
        ArgumentNullException.ThrowIfNull(increment);
        Add(increment.Organization, increment.Project, increment.Meter, increment.Count);
    }
}

// FirstRecordedAt is when the first count of the increment was recorded since the last flush: the flush drops counts of a
// target deleted meanwhile, or of an earlier target of the same name (424-390).
public sealed record KeyValueUsageIncrement(string Organization, string Project, string Meter, long Count)
{
    public DateTimeOffset FirstRecordedAt { get; init; }
}

public sealed class KeyValueUsageRecorder : IKeyValueUsageRecorder
{
    private readonly ConcurrentDictionary<(string Organization, string Project, string Meter), Counter> _counters = new();
    private readonly TimeProvider _timeProvider;

    public KeyValueUsageRecorder(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Add(string organization, string project, string meter, long count = 1)
    {
        if (count == 0)
        {
            return;
        }

        Add((organization, project, meter), new Counter(count, _timeProvider.GetUtcNow()));
    }

    public void Return(KeyValueUsageIncrement increment)
    {
        ArgumentNullException.ThrowIfNull(increment);

        if (increment.Count == 0)
        {
            return;
        }

        Add((increment.Organization, increment.Project, increment.Meter), new Counter(increment.Count, increment.FirstRecordedAt));
    }

    public IReadOnlyList<KeyValueUsageIncrement> Drain()
    {
        var drained = new List<KeyValueUsageIncrement>();

        foreach (var key in _counters.Keys.ToArray())
        {
            if (_counters.TryRemove(key, out var counter) && counter.Count != 0)
            {
                drained.Add(new KeyValueUsageIncrement(key.Organization, key.Project, key.Meter, counter.Count) { FirstRecordedAt = counter.FirstRecordedAt });
            }
        }

        return drained;
    }

    // Counts add up; the earlier first record wins.
    private void Add((string Organization, string Project, string Meter) key, Counter counter)
    {
        _counters.AddOrUpdate(
            key,
            counter,
            (_, current) => new Counter(
                current.Count + counter.Count,
                current.FirstRecordedAt <= counter.FirstRecordedAt ? current.FirstRecordedAt : counter.FirstRecordedAt));
    }

    private readonly record struct Counter(long Count, DateTimeOffset FirstRecordedAt);
}

// The day documents of a project.
public interface IKeyValueUsageStore
{
    Task IncrementAsync(string organization, string project, DateOnly day, IReadOnlyDictionary<string, long> counters, CancellationToken cancellationToken = default);

    Task SetGaugesAsync(string organization, string project, DateOnly day, IReadOnlyDictionary<string, long> gauges, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<KeyValueUsageDay>> GetDaysAsync(string organization, string project, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}

// The flush, the daily snapshot and the report.
public interface IKeyValueUsageService
{
    Task FlushAsync(CancellationToken cancellationToken = default);

    // The gauges of every project for one day, from the stored items.
    Task TakeSnapshotAsync(DateOnly day, CancellationToken cancellationToken = default);

    Task<KeyValueUsageReport> GetReportAsync(string organization, string project, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}
