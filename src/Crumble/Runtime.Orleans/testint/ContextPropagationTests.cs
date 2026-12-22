using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// The execution context travels along a chain of crumbs: its key as the grain key, its flags and properties in the
/// Orleans request context.
/// </summary>
public class ContextPropagationTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    private const string Property = ContextRequest.PropertyName + "=";

    [Fact]
    public async Task A_chain_keeps_the_context_key_of_its_first_call()
    {
        var chain = await Executor("tenant-a").Enter(new ContextRequest());

        chain.Length.ShouldBe(3);
        chain.ShouldAllBe(hop => hop.ContextKey == "tenant-a" && hop.ProviderKey == "tenant-a");
    }

    [Fact]
    public async Task Flags_and_properties_reach_every_crumb_of_a_chain()
    {
        // Leave another flag and property on both silos first, which a context shared by the crumbs of a silo would
        // carry into the chain below.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Executor($"tenant-b{i}").Enter(new ContextRequest(Flag: "stale", Property: "stale"))));

        var chain = await Executor("tenant-b").Enter(new ContextRequest(Flag: "first", Property: "b"));

        chain[0].Flags.ShouldBe(["first"]);
        chain[1].Flags.ShouldBe(["first", ContextCrumbs.RelayFlag]);
        chain[2].Flags.ShouldBe(["first", ContextCrumbs.RelayFlag]);
        chain.ShouldAllBe(hop => hop.Properties.SequenceEqual(new[] { Property + "b" }));
    }

    [Fact]
    public async Task Each_crumb_of_a_chain_has_an_execution_context_of_its_own()
    {
        var chain = await Executor("tenant-c").Enter(new ContextRequest());

        chain.Select(static hop => hop.ExecutionId).Distinct().Count().ShouldBe(3);
        chain.ShouldAllBe(hop => hop.IsPipelineContext);
    }

    [Fact]
    public async Task A_volume_client_gets_the_context_of_the_crumb_it_is_injected_into()
    {
        var chain = await Executor("tenant-d").Enter(new ContextRequest(Flag: "volume"));

        chain.ShouldAllBe(hop => hop.IsVolumeContext && hop.IsPipelineContext && hop.ContextKey == "tenant-d");
        chain[2].Flags.ShouldContain("volume");
    }

    [Fact]
    public async Task Chains_under_different_context_keys_run_at_the_same_time_without_sharing_their_context()
    {
        var keys = Enumerable.Range(0, 8).Select(static index => $"tenant-{index}").ToArray();
        var meeting = Guid.NewGuid().ToString("N");

        // every first crumb waits at the meeting until all of them run, so the chains certainly overlap
        var chains = await Task.WhenAll(keys.Select(key => Executor(key).Enter(
            new ContextRequest(Flag: $"flag-{key}", Property: key, Meeting: meeting, Parties: keys.Length))));

        for (var index = 0; index < keys.Length; index++)
        {
            var key = keys[index];
            var chain = chains[index];

            chain.ShouldAllBe(hop => hop.ContextKey == key && hop.ProviderKey == key && hop.IsVolumeContext && hop.IsPipelineContext);
            chain[2].Flags.ShouldBe([$"flag-{key}", ContextCrumbs.RelayFlag]);
            chain[2].Properties.ShouldBe([Property + key]);
        }
    }

    [Fact]
    public async Task A_call_without_a_context_key_runs_under_default_with_nothing_left_from_other_calls()
    {
        await Executor("tenant-e").Enter(new ContextRequest(Flag: "left-over", Property: "e"));

        var chain = await new ContextCrumbsExecutor(fixture.Cluster.GrainFactory, null).Enter(new ContextRequest());

        chain.ShouldAllBe(hop => hop.ContextKey == "default" && hop.ProviderKey == "default" && hop.Properties.Length == 0);
        chain[0].Flags.ShouldBeEmpty();
        chain[2].Flags.ShouldBe([ContextCrumbs.RelayFlag]);
    }

    [Fact]
    public async Task A_grain_that_is_not_a_crumb_runs_outside_the_context_of_the_crumb_that_calls_it()
    {
        var reports = await Executor("tenant-f").AskGrain(Guid.NewGuid());

        reports.Select(report => report.ContextKey).ShouldBe(["tenant-f", null, "tenant-f"]);
        reports[1].Silo.ShouldBe(reports[0].Silo, "the grain runs on the crumb's silo, where the crumb's flow could reach it");
    }

    [Fact]
    public async Task Changes_a_crumb_makes_in_an_awaited_method_reach_the_next_crumb()
    {
        var chain = await Executor("tenant-g").Enter(
            new ContextRequest(Flag: "before", Property: "before", LaterFlag: "after", LaterProperty: "after"));

        chain[0].Flags.ShouldBe(["after"]);
        chain[1].Flags.ShouldBe(["after", ContextCrumbs.RelayFlag]);
        chain[2].Flags.ShouldBe(["after", ContextCrumbs.RelayFlag]);
        chain.ShouldAllBe(hop => hop.Properties.SequenceEqual(new[] { Property + "after" }));
    }

    [Fact]
    public async Task An_executor_with_a_provider_of_its_own_calls_under_its_key_and_passes_the_flags_on()
    {
        var report = await Executor("tenant-h").Switch("tenant-i");

        report.ContextKey.ShouldBe("tenant-i");
        report.ProviderKey.ShouldBe("tenant-i");
        report.Flags.ShouldBe(["switched"]);
    }

    [Fact]
    public void Outside_a_crumb_the_provider_gives_no_key_and_a_new_default_context_each_time()
    {
        var provider = fixture.Cluster.GetSiloServiceProvider().GetRequiredService<ICrumbExecutionContextProvider>();

        var first = provider.GetExecutionContext();
        var second = provider.GetExecutionContext();

        provider.ContextKey.ShouldBeNull();
        first.ContextKey.ShouldBe("default");
        first.Flags.ShouldBeEmpty();
        first.ShouldNotBeSameAs(second);
    }

    private ContextCrumbsExecutor Executor(string contextKey)
    {
        return new ContextCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey(contextKey));
    }
}
