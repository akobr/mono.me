using Moq;
using Orleans;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class RunningCrumbContextCallFilterTests
{
    public RunningCrumbContextCallFilterTests()
    {
        RequestContext.Clear();
    }

    [Fact]
    public async Task A_call_of_a_running_crumb_carries_its_context_and_leaves_the_crumbs_flow_as_it_was()
    {
        var running = new CrumbExecutionContext { Flags = { "a" }, Properties = { ["tenant"] = "b" } };
        RequestContext.Set(OrleansCrumbExecutionContext.FlagPrefix + "stale", true);
        var call = new CapturingCall();

        using (RunningCrumbContext.Enter(running))
        {
            await new RunningCrumbContextCallFilter().Invoke(call.Context);
        }

        call.Entries.ShouldBe(
            new Dictionary<string, object>
            {
                [OrleansCrumbExecutionContext.FlagPrefix + "a"] = true,
                [OrleansCrumbExecutionContext.PropertyPrefix + "tenant"] = "b",
            },
            ignoreOrder: true);
        RequestContext.Keys.ShouldBe([OrleansCrumbExecutionContext.FlagPrefix + "stale"]);
    }

    [Fact]
    public async Task A_call_outside_a_crumb_carries_the_request_context_as_it_is()
    {
        RequestContext.Set(OrleansCrumbExecutionContext.FlagPrefix + "a", true);
        var call = new CapturingCall();

        await new RunningCrumbContextCallFilter().Invoke(call.Context);

        call.Entries.ShouldBe(new Dictionary<string, object> { [OrleansCrumbExecutionContext.FlagPrefix + "a"] = true });
    }

    /// <summary>A grain call that records the request context it is sent with, after an await of its own.</summary>
    private sealed class CapturingCall
    {
        public CapturingCall()
        {
            var context = new Mock<IOutgoingGrainCallContext>(MockBehavior.Strict);
            context.Setup(call => call.Invoke()).Returns(async () =>
            {
                Entries = RequestContext.Entries.ToDictionary(entry => entry.Key, entry => entry.Value);
                await Task.Yield();
            });
            Context = context.Object;
        }

        public IOutgoingGrainCallContext Context { get; }

        public Dictionary<string, object> Entries { get; private set; } = [];
    }
}
