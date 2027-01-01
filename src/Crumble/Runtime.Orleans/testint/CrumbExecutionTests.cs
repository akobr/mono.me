using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class CrumbExecutionTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    private ChainedCrumbsExecutor ChainedExecutor => new(fixture.Cluster.GrainFactory, null);

    private OrderCrumbsExecutor OrderExecutor => new(fixture.Cluster.GrainFactory, null);

    [Fact]
    public async Task A_crumb_calls_another_crumb_through_its_generated_executor()
    {
        (await ChainedExecutor.First()).ShouldBe("from second");
    }

    [Fact]
    public async Task A_crumb_answers_when_the_journal_fails()
    {
        var flags = new OrleansCrumbExecutionContext().Flags;
        flags.Add(BreakableJournal.BrokenFlag);

        try
        {
            (await ChainedExecutor.First()).ShouldBe("from second");
        }
        finally
        {
            flags.Remove(BreakableJournal.BrokenFlag);
        }
    }

    [Fact]
    public async Task A_model_of_this_project_travels_to_a_crumb_and_back()
    {
        var order = new Order("A-1", 4);

        (await OrderExecutor.Quantity(order)).ShouldBe(4);
        (await OrderExecutor.Echo(order)).ShouldBe(order);
        (await OrderExecutor.Twice(order)).ShouldBe([order, order]);
    }

    [Fact]
    public async Task An_enum_travels_to_a_crumb_and_back_without_a_serializer_attribute()
    {
        (await OrderExecutor.Next(OrderStatus.Open)).ShouldBe(OrderStatus.Closed);
        (await OrderExecutor.Next(OrderStatus.Closed)).ShouldBeNull();
    }

    [Fact]
    public async Task A_message_model_travels_without_an_attribute_of_orleans()
    {
        var message = new MessageModel { MessageId = "1", MessageText = "text" };
        var other = new MessageModel { MessageId = "2", MessageText = string.Empty };

        (await OrderExecutor.Read(message)).ShouldBe("text");
        (await OrderExecutor.Unpack(new MessageEnvelope(message, [other, message]))).ShouldBe([message, other, message]);
    }

    [Fact]
    public async Task Crumbs_run_across_the_silos_of_the_cluster()
    {
        var grains = Enumerable.Range(0, 40)
            .Select(index => fixture.Cluster.GrainFactory.GetGrain<IPlacementCrumbsWhereAmIGrain>($"context-{index}").ExecuteCrumb());

        var silos = await Task.WhenAll(grains);

        silos.Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_synchronized_crumb_handles_one_call_at_a_time_for_a_context_key()
    {
        var grain = fixture.Cluster.GrainFactory.GetGrain<ISynchronizedCrumbsWorkGrain>("one");

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => grain.ExecuteCrumb()));

        SynchronizedCrumbs.MostRunning.ShouldBe(1);
    }
}
