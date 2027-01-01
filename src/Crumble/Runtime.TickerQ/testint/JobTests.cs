using System.Diagnostics;
using System.Text;
using _42.Crumble.SourceGenerator.Shared.UnitTests;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces;
using TickerQ.Utilities.Interfaces.Managers;
using Xunit;
using SharedKeys = _42.Crumble.SourceGenerator.Shared.UnitTests.CrumbKeys;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>What a job of TickerQ is for a crumb: its life in the store, its request, and what it does not inherit.</summary>
public sealed class JobTests : IAsyncDisposable
{
    private readonly Application _application = new(static services => services.AddSingleton<WorkLog>());

    public ValueTask DisposeAsync() => _application.DisposeAsync();

    [Fact]
    public async Task A_call_is_a_job_with_the_context_and_the_input_until_the_crumb_has_ended()
    {
        string id;

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = "tenant-a", Properties = { ["number"] = 1 } }))
        {
            id = await _application.Flow.StartCrumbAsync(SharedKeys.EventCrumbs.Filed, "in/a.json");
        }

        await _application.Checkpoint.NextArrival();
        var job = await FindJob(id);
        job.ShouldNotBeNull().Function.ShouldBe(SharedKeys.EventCrumbs.Filed);
        var request = Encoding.UTF8.GetString(job.Request);
        request.ShouldContain("\"contextKey\":\"tenant-a\"");
        request.ShouldContain("in/a.json");

        _application.Checkpoint.Open();
        await _application.StopAsync();
        (await FindJob(id)).ShouldBeNull();
    }

    [Fact]
    public async Task A_sequence_that_is_computed_when_it_is_read_is_an_input_and_an_output()
    {
        var crumbs = _application.Get<ISequenceCrumbsExecutor>();

        var numbers = await crumbs.Count(4);

        numbers.ShouldBe([1, 2, 3, 4]);
        (await crumbs.Sum(Double(numbers))).ShouldBe(20);

        static IEnumerable<int> Double(IEnumerable<int> numbers)
        {
            foreach (var number in numbers)
            {
                yield return 2 * number;
            }
        }
    }

    [Fact]
    public async Task A_crumb_that_fails_leaves_no_job()
    {
        var id = await _application.Flow.StartCrumbAsync(SharedKeys.OrderCrumbs.Fail, "no stock");

        await _application.StopAsync();

        (await FindJob(id)).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"hostId":"6b0c8c58-4a0c-4d6e-9f0e-0f6f7f1f0a11","contextKey":"default","flags":[],"properties":{},"input":"in/a.json"}""")]
    [InlineData("""{"contextKey":"default","flags":[],"properties":{},"input":"in/a.json"}""")]
    [InlineData("not a request")]
    [InlineData("")]
    public async Task A_job_that_no_call_of_this_process_made_is_deleted_and_does_not_run(string request)
    {
        var id = await AddForeignJob(request);

        await WaitUntil(async () => await FindJob(id.ToString()) is null);
        _application.Checkpoint.MoreArrivals.ShouldBe(0);
    }

    [Fact]
    public async Task A_crumb_sees_nothing_that_flows_with_an_earlier_caller()
    {
        LeakCrumbs.Flowing.Value = "of the first caller";

        foreach (var _ in Enumerable.Range(0, 50))
        {
            (await _application.Get<ILeakCrumbsExecutor>().GetFlowing()).ShouldBeNull();
        }
    }

    [Fact]
    public async Task A_crumb_belongs_to_the_trace_of_its_caller_and_only_then()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == Telemetry.ACTIVITY_SOURCE_NAME,
            Sample = static (ref _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        var crumbs = _application.Get<ILeakCrumbsExecutor>();

        using (var activity = new Activity("caller").Start())
        {
            (await crumbs.GetTrace()).ShouldBe(activity.TraceId.ToString());
            (await crumbs.CallGetTrace()).ShouldBe(activity.TraceId.ToString());
        }

        var traces = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => crumbs.GetTrace()));
        traces.ShouldBeUnique();
    }

    private static async Task WaitUntil(Func<Task<bool>> condition)
    {
        var stopwatch = Stopwatch.StartNew();

        while (!await condition())
        {
            stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
            await Task.Delay(20);
        }
    }

    private Task<TimeTickerEntity?> FindJob(string id)
    {
        return _application.Get<ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity>>().GetTimeTickerById(Guid.Parse(id), CancellationToken.None)!;
    }

    private async Task<Guid> AddForeignJob(string request)
    {
        var id = Guid.CreateVersion7();
        var result = await _application.Get<ITimeTickerManager<TimeTickerEntity>>().AddAsync(
            new TimeTickerEntity { Id = id, Function = SharedKeys.EventCrumbs.Filed, Request = Encoding.UTF8.GetBytes(request) },
            CancellationToken.None);
        result.IsSucceeded.ShouldBeTrue();
        return id;
    }
}
