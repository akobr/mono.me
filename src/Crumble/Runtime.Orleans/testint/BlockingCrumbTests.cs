using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A crumb that returns no task blocks while it waits. It must not hold the turn of its grain meanwhile, because Orleans
/// needs this turn to send a call and to give its answer back.
/// </summary>
public class BlockingCrumbTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    [Fact]
    public async Task A_crumb_that_returns_no_task_can_wait_for_each_call()
    {
        var calls = Enum.GetValues<BlockingCall>();

        // each under a key of its own: the calls of one key share the activations of a silo
        var ended = await Task.WhenAll(calls.Select(call => Executor($"blocking-{call}").WaitFor(call)));

        calls.Where((_, index) => !ended[index]).ShouldBeEmpty();
    }

    [Fact]
    public async Task It_passes_its_context_on_to_the_crumbs_it_waits_for()
    {
        var chain = await Executor("blocking-context").Enter(new ContextRequest(Flag: "first", Property: "b"));

        chain.Length.ShouldBe(3);
        chain.ShouldAllBe(static hop => hop.ContextKey == "blocking-context" && hop.ProviderKey == "blocking-context");
        chain.ShouldAllBe(static hop => hop.IsPipelineContext && hop.IsVolumeContext);
        chain.ShouldAllBe(static hop => hop.Properties.SequenceEqual(new[] { ContextRequest.PropertyName + "=b" }));
        chain[0].Flags.ShouldBe(["first"]);
        chain[2].Flags.ShouldBe(["first", ContextCrumbs.RelayFlag]);
    }

    [Fact]
    public async Task Its_caller_gets_the_failure_of_a_crumb_it_waits_for()
    {
        var failure = await Should.ThrowAsync<InvalidOperationException>(() => Executor("blocking-failure").WaitForFailure());

        failure.Message.ShouldBe("This crumb always fails.");
    }

    [Fact]
    public async Task A_synchronized_one_still_runs_alone_while_it_waits()
    {
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Executor("blocking-alone").Alone()));

        BlockingCrumbs.MostRunningAlone.ShouldBe(1);
    }

    private BlockingCrumbsExecutor Executor(string contextKey)
    {
        return new BlockingCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey(contextKey));
    }
}
