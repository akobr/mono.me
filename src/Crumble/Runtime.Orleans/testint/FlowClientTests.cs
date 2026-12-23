using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The flow client as an application gets it, and that it reaches the same grains as the generated executors.</summary>
public class FlowClientTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    private IServiceProvider Client => fixture.Cluster.ServiceProvider;

    private IFlowClient Flow => Client.GetRequiredService<IFlowClient>();

    [Fact]
    public async Task An_application_calls_a_crumb_by_its_key()
    {
        (await Flow.ExecuteCrumbAsync<string>(CrumbKeys.ChainedCrumbs.Second)).ShouldBe("from second");
        (await Flow.ExecuteCrumbAsync<Order, int>(CrumbKeys.OrderCrumbs.Quantity, new Order("A-1", 4))).ShouldBe(4);
    }

    [Fact]
    public async Task An_application_calls_a_crumb_by_the_name_of_its_method()
    {
        var crumbs = new DelegateCrumbs(null!, null!);
        var started = new StartedCrumbs(null!, null!);

        await Flow.ExecuteCrumbAsync(crumbs.Note);
        await Flow.ExecuteCrumbAsync(crumbs.NoteInput, "a");
        (await Flow.ExecuteCrumbAsync<string>(crumbs.Read)).ShouldBe("default: read");
        (await Flow.ExecuteCrumbAsync<string, string>(crumbs.ReadInput, "b")).ShouldBe("default: read b");
        var first = await Flow.StartCrumbAsync(started.Report);
        var second = await Flow.StartCrumbAsync(started.ReportWithOutput, "c");

        DelegateCrumbs.NotesOf("default").ShouldBe(["default: ran", "default: ran with a"]);
        (await StartedCrumbs.RunOf(first)).Input.ShouldBeNull();
        (await StartedCrumbs.RunOf(second)).Input.ShouldBe("c");
    }

    [Fact]
    public async Task A_crumb_calls_the_crumbs_of_its_class_by_the_names_of_their_methods()
    {
        var executor = new DelegateCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey("tenant-e"));

        var results = await executor.CallEachForm();

        DelegateCrumbs.NotesOf("tenant-e").ShouldBe(["tenant-e: ran", "tenant-e: ran with a"]);
        results[..2].ShouldBe(["tenant-e: read", "tenant-e: read b"]);
        (await StartedCrumbs.RunOf(results[2])).ContextKey.ShouldBe("tenant-e");
        (await StartedCrumbs.RunOf(results[3])).ShouldSatisfyAllConditions(
            static run => run.ContextKey.ShouldBe("tenant-e"),
            static run => run.Input.ShouldBe("c"));
    }

    [Fact]
    public async Task Outside_a_crumb_both_ways_call_under_the_default_key()
    {
        (await Flow.ExecuteCrumbAsync<string>(CrumbKeys.FlowCrumbs.OwnKey)).ShouldBe("default");
        (await Client.GetRequiredService<IFlowCrumbsExecutor>().OwnKey()).ShouldBe("default");
    }

    [Fact]
    public async Task A_crumb_passes_its_context_key_on_in_both_ways()
    {
        var executor = new FlowCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey("tenant-a"));

        (await executor.KeysOfChain()).ShouldBe(["tenant-a", "tenant-a", "tenant-a"]);
    }

    [Fact]
    public async Task A_synchronized_crumb_handles_one_call_at_a_time_from_both_ways()
    {
        var executor = new FlowCrumbsExecutor(fixture.Cluster.GrainFactory, CrumbExecutionContextProvider.FromContextKey("tenant-b"));

        await executor.CallAloneInBothWays();

        FlowCrumbs.MostRunningAlone.ShouldBe(1);
    }

    [Fact]
    public async Task An_unknown_key_is_named()
    {
        var exception = await Should.ThrowAsync<KeyNotFoundException>(() => Flow.ExecuteCrumbAsync("No.Such.Crumb"));

        exception.Message.ShouldContain("'No.Such.Crumb'");
        exception.Message.ShouldContain("AddCrumbs()");
    }

    [Fact]
    public async Task A_call_that_does_not_fit_the_crumb_names_the_crumb()
    {
        var exception = await Should.ThrowAsync<InvalidCastException>(() => Flow.ExecuteCrumbAsync<int>(CrumbKeys.ChainedCrumbs.Second));

        exception.Message.ShouldContain(CrumbKeys.ChainedCrumbs.Second);
        exception.Message.ShouldContain("System.Int32");
    }

    [Fact]
    public void The_grain_is_the_one_orleans_gives_and_is_looked_up_once()
    {
        var real = fixture.Cluster.GrainFactory;
        var expected = real.GetGrain<IFlowCrumbsAloneGrain>("tenant-c");
        var factory = new Mock<IGrainFactory>(MockBehavior.Strict);
        factory.Setup(it => it.GetGrain<IFlowCrumbsAloneGrain>("tenant-c", null)).Returns(expected);
        factory.Setup(it => it.GetGrain(It.IsAny<GrainId>(), It.IsAny<GrainInterfaceType>())).Returns<GrainId, GrainInterfaceType>(real.GetGrain);
        var provider = CrumbExecutionContextProvider.FromContextKey("tenant-c");

        var first = factory.Object.GetCrumbGrain<IFlowCrumbsAloneGrain>(provider);
        var second = factory.Object.GetCrumbGrain<IFlowCrumbsAloneGrain>(provider);
        var byType = factory.Object.GetCrumbGrain(typeof(IFlowCrumbsAloneGrain), provider);

        first.ShouldBe(expected);
        second.ShouldBe(expected);
        second.GetType().ShouldBe(expected.GetType());
        byType.ShouldBe(expected);
        factory.Verify(it => it.GetGrain<IFlowCrumbsAloneGrain>("tenant-c", null), Times.Once);
        factory.Verify(it => it.GetGrain(It.IsAny<GrainId>(), It.IsAny<GrainInterfaceType>()), Times.Exactly(2));
    }

    [Fact]
    public void What_one_factory_found_is_not_used_for_another()
    {
        var provider = CrumbExecutionContextProvider.FromContextKey("tenant-g");
        var grain = fixture.Cluster.GrainFactory.GetGrain<IFlowCrumbsAloneGrain>("tenant-g");

        foreach (var factory in new[] { new Mock<IGrainFactory>(), new Mock<IGrainFactory>() })
        {
            factory.Setup(it => it.GetGrain<IFlowCrumbsAloneGrain>("tenant-g", null)).Returns(grain);

            factory.Object.GetCrumbGrain<IFlowCrumbsAloneGrain>(provider);

            factory.Verify(it => it.GetGrain<IFlowCrumbsAloneGrain>("tenant-g", null), Times.Once);
        }
    }
}
