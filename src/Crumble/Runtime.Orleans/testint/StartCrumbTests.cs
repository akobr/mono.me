using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What the caller of a started crumb gets, and where a failure of the crumb goes.</summary>
public class StartCrumbTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    private IFlowClient Flow => fixture.Cluster.ServiceProvider.GetRequiredService<IFlowClient>();

    [Fact]
    public async Task The_returned_id_is_the_one_of_the_execution()
    {
        var first = await Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.Report);
        var second = await Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportWithOutput, "text");

        (await StartedCrumbs.RunOf(first)).ContextKey.ShouldBe("default");
        (await StartedCrumbs.RunOf(second)).Input.ShouldBe("text");
        second.ShouldNotBe(first);
    }

    [Fact]
    public async Task A_start_does_not_wait_for_the_crumb()
    {
        var gate = Guid.NewGuid().ToString();
        var id = await Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportBehind, gate);
        var run = StartedCrumbs.RunOf(id);

        run.IsCompleted.ShouldBeFalse();
        StartedCrumbs.Open(gate);
        (await run).Input.ShouldBe(gate);
    }

    [Fact]
    public async Task A_started_crumb_runs_in_the_context_of_its_caller()
    {
        var executor = new StartedCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey("tenant-d"));

        var id = await executor.StartReport("flag-of-caller");

        var run = await StartedCrumbs.RunOf(id);
        run.ContextKey.ShouldBe("tenant-d");
        run.Flags.ShouldBe(["flag-of-caller"]);
        run.Properties.ShouldBe(["origin=set with flag-of-caller"]);
    }

    [Fact]
    public async Task A_synchronized_crumb_can_start_itself()
    {
        var id = await Flow.ExecuteCrumbAsync<bool, string?>(CrumbKeys.StartedCrumbs.StartItself, true);

        (await StartedCrumbs.RunOf(id!)).ContextKey.ShouldBe("default");
    }

    [Fact]
    public async Task A_failure_of_a_started_crumb_is_logged_with_its_id()
    {
        var id = await Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.Fail);

        var (message, exception) = await SiloLog.ErrorWith(id);
        message.ShouldContain(CrumbKeys.StartedCrumbs.Fail);
        message.ShouldContain("default");
        exception.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("This crumb always fails.");
    }

    [Fact]
    public async Task A_started_crumb_that_cannot_be_created_is_logged_with_its_id()
    {
        var id = await Flow.StartCrumbAsync(CrumbKeys.IncompleteCrumbs.Work);

        var (message, exception) = await SiloLog.ErrorWith(id);
        message.ShouldContain(nameof(IncompleteCrumbs));
        exception.ShouldNotBeNull().Message.ShouldContain(nameof(IncompleteCrumbs.IMissingService));
    }

    [Fact]
    public async Task A_started_crumb_whose_middleware_cannot_be_created_is_logged_with_its_id()
    {
        var executor = new StartedCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey("tenant-f"));

        var id = await executor.StartReport(RecordingMiddlewaresProvider.BrokenFlag);

        var (message, exception) = await SiloLog.ErrorWith(id);
        message.ShouldContain(CrumbKeys.StartedCrumbs.ReportWithOutput);
        message.ShouldContain("tenant-f");
        exception.ShouldNotBeNull().Message.ShouldBe("This middleware cannot be created.");
    }

    [Fact]
    public async Task A_started_crumb_whose_services_cannot_be_disposed_is_logged_with_its_id()
    {
        var id = await Flow.StartCrumbAsync(CrumbKeys.UndisposableCrumbs.Work);

        var (_, exception) = await SiloLog.ErrorWith(id);
        exception.ShouldNotBeNull().Message.ShouldBe("This service cannot be disposed.");
    }

    [Theory]
    [InlineData(nameof(ICrumbTracer.LogBeforeMiddlewaresAsync))]
    [InlineData(nameof(ICrumbTracer.LogBeforeCrumbExecution))]
    [InlineData(nameof(ICrumbTracer.LogAfterCrumbExecution))]
    [InlineData(nameof(ICrumbTracer.LogAfterMiddlewaresAsync))]
    [InlineData(nameof(ICrumbTracer.Dispose))]
    public async Task A_failure_of_the_tracer_is_logged_with_the_id_of_the_execution(string method)
    {
        var id = await StartWithFlag(CrumbKeys.StartedCrumbs.Report, BreakableTracerFactory.FlagOf(method));

        var (_, exception) = await SiloLog.ErrorWith(id);
        exception.ShouldNotBeNull().Message.ShouldBe(BreakableTracerFactory.Message);
    }

    [Fact]
    public async Task A_failure_that_the_tracer_cannot_log_is_logged_with_the_id_of_the_execution()
    {
        var id = await StartWithFlag(CrumbKeys.StartedCrumbs.Fail, BreakableTracerFactory.FlagOf(nameof(ICrumbTracer.LogException)));

        var (message, exception) = await SiloLog.ErrorWith(id);
        message.ShouldContain(CrumbKeys.StartedCrumbs.Fail);
        exception.ShouldNotBeNull().Message.ShouldBe("This crumb always fails.");
    }

    [Fact]
    public async Task A_failure_of_the_journal_is_logged_with_the_id_and_the_crumb_runs()
    {
        var id = await StartWithFlag(CrumbKeys.StartedCrumbs.Report, BreakableJournal.BrokenFlag);

        await StartedCrumbs.RunOf(id);
        var (message, exception) = await SiloLog.ErrorWith(id);
        message.ShouldContain(CrumbKeys.StartedCrumbs.Report);
        exception.ShouldNotBeNull().Message.ShouldBe(BreakableJournal.Message);
    }

    [Fact]
    public async Task What_cannot_be_started_fails_at_the_caller()
    {
        await Should.ThrowAsync<KeyNotFoundException>(() => Flow.StartCrumbAsync("No.Such.Crumb"));
        await Should.ThrowAsync<InvalidCastException>(() => Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportWithOutput, 5));
        await Should.ThrowAsync<InvalidCastException>(() => Flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportWithOutput));
        await Should.ThrowAsync<CodecNotFoundException>(() => Flow.StartCrumbAsync<object>(CrumbKeys.StartedCrumbs.TakeAnything, new NotSerializable()));
    }

    /// <summary>A flag of a context is in the Orleans request context, which goes along with the start.</summary>
    private Task<string> StartWithFlag(string crumbKey, string flag)
    {
        new OrleansCrumbExecutionContext().Flags.Add(flag);
        return Flow.StartCrumbAsync(crumbKey);
    }

    private sealed class NotSerializable;
}
