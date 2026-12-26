using System.Diagnostics;
using _42.Crumble.Testing;
using Azure;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

/// <summary>Each run of a crumb by a message is in the metric <c>crumble.actions</c> once, and has a span.</summary>
public sealed class MessageTelemetryTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Actions);
    private readonly Polling _polling = new();

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task Each_run_of_a_crumb_is_counted_with_its_own_outcome()
    {
        _polling.With("good").With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("text");

        await _polling.Poll();
        _runs.Outcomes.ShouldBe(["success", "failure"], ignoreOrder: true);

        await _polling.PollAgain();
        _runs.Outcomes.ShouldBe(["success", "failure", "failure"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_message_that_cannot_be_deleted_is_no_failure_of_its_crumb()
    {
        _polling.Queue.DeleteFailure = new RequestFailedException("delete");
        _polling.With("crumb");
        _polling.Queue.Put("text");

        await _polling.Poll();

        _runs.Outcomes.ShouldBe(["success"]);
        _polling.Log.Errors.ShouldHaveSingleItem().ShouldContain("could not be settled");
    }

    [Fact]
    public async Task The_id_of_a_message_is_on_the_span_and_not_in_the_metric()
    {
        // each value of a tag of a metric is a time series of its own
        using var flow = new Activity("test").Start();
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source == Telemetry.ActivitySource,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span =>
            {
                if (span.TraceId == flow.TraceId)
                {
                    spans.Add(span);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        _polling.With("bad", static _ => throw new InvalidOperationException("why"));
        var id = _polling.Queue.Put("text");

        await _polling.Poll();

        var run = spans.ShouldHaveSingleItem();
        run.TagObjects.ShouldBe([new("actionType", "message"), new("queueKey", "orders"), new("messageId", id), new("crumbKey", "bad")]);
        run.Status.ShouldBe(ActivityStatusCode.Error);
        run.StatusDescription.ShouldBe("why");
        _runs.Tags.ShouldHaveSingleItem().ShouldBe([new("outcome", "failure"), new("actionType", "message"), new("queueKey", "orders")]);
    }
}
