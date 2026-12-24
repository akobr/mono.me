using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace _42.Crumble.Testing;

/// <summary>
/// Keeps what a counter of Crumble adds in the flow of the test that created the recorder. The counters are static, so
/// tests that run at the same time add to the same ones, but a counter calls its listeners in the flow that adds.
/// The tests of the triggers link this file.
/// </summary>
internal sealed class MetricRecorder : IDisposable
{
    private static readonly AsyncLocal<MetricRecorder?> Current = new();

    private readonly ConcurrentQueue<string> _outcomes = new();
    private readonly ConcurrentQueue<KeyValuePair<string, object?>[]> _tags = new();
    private readonly MeterListener _listener = new();

    public MetricRecorder(Counter<long> counter)
    {
        Current.Value = this;
        _listener.SetMeasurementEventCallback<long>(Record);
        _listener.EnableMeasurementEvents(counter);
        _listener.Start();
    }

    /// <summary>
    /// Gets one entry for each measurement, the value of its tag <c>outcome</c>. A measurement of something else than
    /// one run is there with everything it has, so a test that compares the list finds it.
    /// </summary>
    public IReadOnlyList<string> Outcomes => [.. _outcomes];

    /// <summary>Gets the tags of each measurement.</summary>
    public IReadOnlyList<KeyValuePair<string, object?>[]> Tags => [.. _tags];

    public void Dispose()
    {
        _listener.Dispose();
        Current.Value = null;
    }

    private void Record(Instrument instrument, long measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
    {
        if (Current.Value != this)
        {
            return;
        }

        _tags.Enqueue(tags.ToArray());
        var outcome = tags.ToArray().SingleOrDefault(static tag => tag.Key == "outcome").Value;
        _outcomes.Enqueue(measurement == 1 && outcome is string text
            ? text
            : $"{measurement} with {string.Join(", ", tags.ToArray())}");
    }
}
