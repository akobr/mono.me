using _42.Crumble.Testing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>Each run of a crumb is in the metric <c>crumble.crumbs</c> once, whatever happens in it.</summary>
public sealed class CrumbCountTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Crumbs);

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task A_crumb_that_completes_is_one_success()
    {
        await new CrumbRun().ExecuteAsync(Complete);

        _runs.Outcomes.ShouldBe(["success"]);
    }

    [Fact]
    public async Task A_crumb_that_fails_is_one_failure()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => new CrumbRun().ExecuteAsync(Fail));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    [Fact]
    public async Task A_middleware_that_fails_after_the_crumb_is_one_failure()
    {
        var run = new CrumbRun().WithMiddleware(static async crumb =>
        {
            await crumb();
            Fail();
        });

        await Should.ThrowAsync<InvalidOperationException>(() => run.ExecuteAsync(Complete));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    [Fact]
    public async Task A_middleware_that_does_not_run_the_crumb_is_one_success()
    {
        await new CrumbRun().WithMiddleware(static _ => Task.CompletedTask).ExecuteAsync(Fail);

        _runs.Outcomes.ShouldBe(["success"]);
    }

    [Fact]
    public async Task A_crumb_that_a_middleware_runs_twice_is_one_run_with_the_last_result()
    {
        var tries = 0;
        var run = new CrumbRun().WithMiddleware(static async crumb =>
        {
            await Should.ThrowAsync<InvalidOperationException>(crumb);
            await crumb();
        });

        await run.ExecuteAsync(() =>
        {
            if (++tries == 1)
            {
                Fail();
            }
        });

        tries.ShouldBe(2);
        _runs.Outcomes.ShouldBe(["success"]);
    }

    [Fact]
    public async Task A_failure_that_a_middleware_only_hides_from_the_caller_is_one_failure()
    {
        await new CrumbRun().WithMiddleware(static crumb => Should.ThrowAsync<InvalidOperationException>(crumb)).ExecuteAsync(Fail);

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    [Fact]
    public async Task A_failure_that_a_middleware_handles_is_one_success()
    {
        var run = new CrumbRun();
        run.WithMiddleware(async crumb =>
        {
            await Should.ThrowAsync<InvalidOperationException>(crumb);
            run.Context.Exception = null;
        });

        await run.ExecuteAsync(Fail);

        _runs.Outcomes.ShouldBe(["success"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failure_of_the_journal_does_not_change_the_count(bool isAtTheBeginning)
    {
        var journal = new BrokenJournal(isAtTheBeginning);

        await new CrumbRun().With<IJournalClient>(journal).ExecuteAsync(Complete);
        await Should.ThrowAsync<InvalidOperationException>(() => new CrumbRun().With<IJournalClient>(journal).ExecuteAsync(Fail));

        _runs.Outcomes.ShouldBe(["success", "failure"]);
    }

    [Fact]
    public async Task A_tracer_that_fails_at_the_end_does_not_change_the_count()
    {
        var tracer = new Mock<ICrumbTracer>();
        tracer
            .Setup(static mock => mock.LogAfterMiddlewaresAsync(It.IsAny<ICrumbInnerExecutionContext>()))
            .ThrowsAsync(Failure());

        await Should.ThrowAsync<InvalidOperationException>(() => new CrumbRun().WithTracer(_ => tracer.Object).ExecuteAsync(Complete));

        _runs.Outcomes.ShouldBe(["success"]);
    }

    [Fact]
    public async Task A_crumb_whose_middleware_cannot_be_created_is_one_failure()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => new CrumbRun().With<IMiddlewaresProvider>(new BrokenMiddlewares()).ExecuteAsync(Complete));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    [Fact]
    public async Task A_crumb_whose_tracer_cannot_be_created_is_one_failure()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => new CrumbRun().WithTracer(static _ => throw Failure()).ExecuteAsync(Complete));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    [Fact]
    public async Task A_crumb_whose_class_cannot_be_created_is_one_failure()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var grainContext = Mock.Of<IGrainContext>(context =>
            context.GrainId == GrainId.Create("crumb", "tenant-a") && context.ActivationServices == services);
        await using var executor = new CrumbExecutor(services.CreateAsyncScope());
        executor.PrepareExecutionContext(new CrumbGrain(grainContext));

        Should.Throw<InvalidOperationException>(() => executor.CreateCrumbInstance<IncompleteCrumb>());

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    private static void Complete()
    {
        // no operation
    }

    private static void Fail() => throw Failure();

    private static InvalidOperationException Failure() => new("test");

    private sealed class CrumbGrain(IGrainContext context) : Grain(context);

    /// <summary>Needs a service that is not registered.</summary>
    private sealed class IncompleteCrumb(IDisposable service)
    {
        public override string? ToString() => service.ToString();
    }

    /// <summary>Fails with the beginning, and so never gets the end, or only with the end.</summary>
    private sealed class BrokenJournal(bool isAtTheBeginning) : IJournalClient
    {
        public Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context) =>
            isAtTheBeginning ? Task.FromException(Failure()) : Task.CompletedTask;

        public Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context) => Task.FromException(Failure());
    }

    private sealed class BrokenMiddlewares : IMiddlewaresProvider
    {
        public IMiddleware GetChainOfMiddlewares(Func<ICrumbInnerExecutionContext, Task> lastMiddleware) => throw Failure();
    }
}
