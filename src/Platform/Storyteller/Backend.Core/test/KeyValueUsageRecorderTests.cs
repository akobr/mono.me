using _42.Platform.Storyteller.KeyValues.Usage;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

// The in-memory usage counters carry when each was first recorded, so the flush can drop the counts of a target deleted
// or re-created meanwhile (424-390).
public class KeyValueUsageRecorderTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Drain_SumsTheCountsAndKeepsTheFirstRecordTime()
    {
        var clock = new FakeTimeProvider(Start);
        var recorder = new KeyValueUsageRecorder(clock);

        recorder.Add("acme", "web", "writes");
        clock.Advance(TimeSpan.FromSeconds(30));
        recorder.Add("acme", "web", "writes", 2);
        recorder.Add("acme", "web", "reads");
        recorder.Add("acme", "web", "zero", 0);

        var drained = recorder.Drain();

        drained.Count.ShouldBe(2);
        drained.Single(increment => increment.Meter == "writes").ShouldBe(new KeyValueUsageIncrement("acme", "web", "writes", 3) { FirstRecordedAt = Start });
        drained.Single(increment => increment.Meter == "reads").FirstRecordedAt.ShouldBe(Start.AddSeconds(30));
        recorder.Drain().ShouldBeEmpty();
    }

    [Fact]
    public void Return_KeepsTheEarlierFirstRecordTime()
    {
        var clock = new FakeTimeProvider(Start);
        var recorder = new KeyValueUsageRecorder(clock);
        recorder.Add("acme", "web", "writes", 5);
        var failed = recorder.Drain().Single();

        // a flush failed; meanwhile new counts came in, later
        clock.Advance(TimeSpan.FromMinutes(10));
        recorder.Add("acme", "web", "writes");
        recorder.Return(failed);
        recorder.Return(failed with { Count = 0 });

        var drained = recorder.Drain().ShouldHaveSingleItem();
        drained.Count.ShouldBe(6);
        drained.FirstRecordedAt.ShouldBe(Start, "a count put back stays as old as it was");
    }

    [Fact]
    public void Return_OfAnotherRecorder_AddsTheCounts()
    {
        IKeyValueUsageRecorder recorder = new CountingRecorder();

        recorder.Return(new KeyValueUsageIncrement("acme", "web", "writes", 4) { FirstRecordedAt = Start });

        ((CountingRecorder)recorder).Added.ShouldBe([("acme", "web", "writes", 4L)]);
    }

    // A recorder without its own Return: the default puts the counts back through Add.
    private sealed class CountingRecorder : IKeyValueUsageRecorder
    {
        public List<(string Organization, string Project, string Meter, long Count)> Added { get; } = [];

        public void Add(string organization, string project, string meter, long count = 1) => Added.Add((organization, project, meter, count));

        public IReadOnlyList<KeyValueUsageIncrement> Drain() => [];
    }
}
