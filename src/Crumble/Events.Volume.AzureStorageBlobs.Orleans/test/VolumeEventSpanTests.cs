using System.Diagnostics;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>What the polling tells about its work: a span of each start, and a log entry of each sweep.</summary>
public class VolumeEventSpanTests
{
    /// <summary>The polling does not wait for the crumb, so the span is a producer, as the one of a time event is.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_start_has_a_span_of_a_producer(bool fails)
    {
        Activity? span = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == Telemetry.ACTIVITY_SOURCE_NAME,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        var polling = new TestPolling(On("in/*"))
        {
            OnStart = () =>
            {
                span = Activity.Current;
                return fails ? throw new InvalidOperationException("why") : Task.CompletedTask;
            },
        };
        await polling.StartAsync();
        polling.Volume.Put("in/a");

        await polling.PassAndSweepAsync();

        span.ShouldNotBeNull();
        (span.OperationName, span.Kind).ShouldBe(("crumble.event", ActivityKind.Producer));
        (span.Status, span.StatusDescription).ShouldBe(fails ? (ActivityStatusCode.Error, "why") : (ActivityStatusCode.Unset, null));
        span.TagObjects.ShouldBe(
        [
            new("eventType", "volume"),
            new("volumeKey", "documents"),
            new("blobPath", "in/a"),
            new("crumbKey", "crumb"),
        ]);
    }

    [Fact]
    public async Task A_start_that_fails_is_logged_and_the_others_go_on()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a", "b", "c");
        var starts = 0;
        polling.OnStart = () => ++starts == 2 ? throw new InvalidOperationException("why") : Task.CompletedTask;

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb c"]);
        polling.Log.Entries.First().ShouldBe("Error: Unable to start crumb of key 'crumb' for 'b' of the volume 'documents'.");
        polling.Log.Entries.ElementAt(1).ShouldEndWith(": 3 entities listed, 3 of them new or changed, 2 crumbs started.");
    }

    [Fact]
    public async Task A_sweep_is_one_entry_that_shows_only_when_it_found_something()
    {
        var polling = new TestPolling(On("in/*"), On("in/1", "other"));
        await polling.StartAsync();
        var start = polling.Clock.GetUtcNow();
        polling.Volume.Put("in/1", "in/2", "in/3", "in/4", "in/5/5");

        await polling.PassAndSweepAsync();
        polling.Volume.Put("in/6/6");
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Log.Entries.ShouldBe(
        [
            $"Information: The volume 'documents' is swept until {start.AddSeconds(570):u}: 5 entities listed, 5 of them new or changed, 5 crumbs started.",
            $"Information: The volume 'documents' is swept until {start.AddSeconds(1_170):u}: 6 entities listed, 1 of them new or changed, 0 crumbs started.",
            $"Debug: The volume 'documents' is swept until {start.AddSeconds(1_770):u}: 6 entities listed, 0 of them new or changed, 0 crumbs started.",
        ]);
    }
}
