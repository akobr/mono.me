using System.Collections.Concurrent;
using System.Diagnostics;
using _42.Crumble.OpenTelemetry;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The trace of crumbs that call each other, as the OpenTelemetry SDK of an application collects it.</summary>
public class TracingTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    [Fact]
    public async Task A_chain_of_crumbs_is_one_trace()
    {
        using var source = new ActivitySource("42.Crumble.Tests");
        var spans = new SpanRecorder();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(source.Name)
            .AddCrumbleTracing()
            .AddProcessor(spans)
            .Build();
        ActivityTraceId trace;

        using (var root = source.StartActivity("caller").ShouldNotBeNull())
        {
            trace = root.TraceId;
            await new ChainedCrumbsExecutor(fixture.Cluster.GrainFactory, null).First();
        }

        // a span of a silo can end shortly after the answer has reached the caller
        var executions = await spans.WaitForAsync(trace, static spans =>
        {
            var executions = spans.Where(static span => span.OperationName == "crumble.crumb.execution").ToArray();
            return executions.Length == 2 && executions.All(execution => AncestorsOf(execution, spans).Any(static span => span.OperationName == "caller"))
                ? executions
                : null;
        });
        executions.Count(execution => AncestorsOf(execution, spans.Of(trace)).Any(executions.Contains)).ShouldBe(1);
    }

    private static IEnumerable<Activity> AncestorsOf(Activity span, IReadOnlyList<Activity> trace)
    {
        while (trace.SingleOrDefault(other => other.SpanId == span.ParentSpanId) is { } parent)
        {
            yield return parent;
            span = parent;
        }
    }

    private sealed class SpanRecorder : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<Activity> _spans = new();

        public IReadOnlyList<Activity> Of(ActivityTraceId trace) => [.. _spans.Where(span => span.TraceId == trace)];

        /// <summary>Waits until <paramref name="find"/> finds something in the spans of the trace that have ended.</summary>
        public async Task<T> WaitForAsync<T>(ActivityTraceId trace, Func<IReadOnlyList<Activity>, T?> find)
            where T : class
        {
            using var timeout = new CancellationTokenSource(Rendezvous.Timeout);

            while (true)
            {
                if (find(Of(trace)) is { } found)
                {
                    return found;
                }

                await Task.Delay(10, timeout.Token);
            }
        }

        public override void OnEnd(Activity data) => _spans.Enqueue(data);
    }
}
