using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Orleans;
using Orleans.Core.Internal;
using Orleans.Runtime;
using Orleans.Timers;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The grains of the three triggers activate on a silo, register their reminder and keep their state.</summary>
public class TriggerGrainTests(TriggerClusterFixture fixture) : IClassFixture<TriggerClusterFixture>
{
    private static readonly DateTime Noon = new(2026, 12, 24, 12, 0, 30, DateTimeKind.Utc);

    private IGrainFactory Grains => fixture.Cluster.GrainFactory;

    [Fact]
    public async Task The_scheduler_starts_with_a_reminder()
    {
        var scheduler = Grains.GetGrain<ITimeActionsSchedulerGrain>("started");

        await scheduler.StartScheduling();

        (await RemindersOf(scheduler)).ShouldBe([("TimeActionsScheduling", TimeSpan.FromMinutes(10))]);
    }

    [Fact]
    public async Task The_scheduler_does_not_start_when_its_reminder_cannot_be_registered()
    {
        var failure = new InvalidOperationException("reminders");
        var reminders = new Mock<IReminderRegistry>();
        reminders
            .Setup(static it => it.RegisterOrUpdateReminder(It.IsAny<GrainId>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .ThrowsAsync(failure);
        var scheduler = new TimeActionsSchedulerGrain(
            Mock.Of<IActionRegistry>(),
            reminders.Object,
            Mock.Of<IPersistentState<SchedulerState>>(),
            Mock.Of<IGrainContext>(),
            Mock.Of<IServiceProvider>(),
            NullLogger<TimeActionsSchedulerGrain>.Instance);

        (await Should.ThrowAsync<InvalidOperationException>(scheduler.StartScheduling)).ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task The_polling_of_each_queue_with_a_receiver_starts_with_a_reminder()
    {
        await Grains.GetGrain<IMessageActionPoolingStartupGrain>("default").StartPooling();

        // "messages" is the queue of a trigger that names none
        foreach (var queue in new[] { "orders", "messages" })
        {
            (await RemindersOf(Grains.GetGrain<IMessageActionPoolingGrain>($"MessagePooling:{queue}")))
                .ShouldBe([("MessagePooling", TimeSpan.FromMinutes(15))]);
        }
    }

    [Fact]
    public async Task The_polling_of_each_declared_volume_starts_with_a_reminder()
    {
        await Grains.GetGrain<IVolumeActionPoolingStartupGrain>("default").StartPooling();

        foreach (var volume in new[] { "invoices", "receipts" })
        {
            (await RemindersOf(Grains.GetGrain<IVolumeActionPoolingGrain>($"VolumePooling:{volume}")))
                .ShouldBe([("VolumePooling", TimeSpan.FromMinutes(10))]);
        }
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("Pooling:orders")]
    [InlineData("MessagePooling:")]
    [InlineData("VolumePooling:")]
    public async Task A_polling_grain_refuses_a_key_without_its_prefix_or_its_source(string key)
    {
        var ofQueue = await Should.ThrowAsync<Exception>(() => Grains.GetGrain<IMessageActionPoolingGrain>(key).StartPooling());
        var ofVolume = await Should.ThrowAsync<Exception>(() => Grains.GetGrain<IVolumeActionPoolingGrain>(key).StartPooling());

        ofQueue.ToString().ShouldContain($"The grain key must be 'MessagePooling:' followed by the key of a queue, but is '{key}'.");
        ofVolume.ToString().ShouldContain($"The grain key must be 'VolumePooling:' followed by the key of a volume, but is '{key}'.");
    }

    [Fact]
    public async Task The_scheduler_keeps_its_state()
    {
        var scheduler = Grains.GetGrain<ITimeActionsSchedulerGrain>("stateful");

        await TickInTwoActivations(scheduler);

        var read = StateStore.ReadBy(scheduler).ShouldHaveSingleItem().ShouldBeOfType<SchedulerState>();
        read.LastSchedulingAt.ShouldBe(Noon);
        read.LastSchedulingAt?.Kind.ShouldBe(DateTimeKind.Utc);
        StateStore.WrittenBy(scheduler).ShouldBe([new SchedulerState(Noon), new SchedulerState(Noon.AddMinutes(10))]);
    }

    [Fact]
    public async Task The_polling_of_a_queue_keeps_its_state()
    {
        var polling = Grains.GetGrain<IMessageActionPoolingGrain>("MessagePooling:orders");

        await TickInTwoActivations(polling);

        // the interval grows with each poll that finds nothing, also when the second one is of another activation
        StateStore.ReadBy(polling).ShouldBe([new MessagePoolingState(Noon, TimeSpan.FromMinutes(10))]);
        StateStore.WrittenBy(polling).Last().ShouldBe(new MessagePoolingState(Noon.AddMinutes(10), TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public async Task The_polling_of_a_volume_keeps_its_state()
    {
        var polling = Grains.GetGrain<IVolumeActionPoolingGrain>("VolumePooling:invoices");

        await TickInTwoActivations(polling);

        StateStore.ReadBy(polling).ShouldBe([new VolumeActionPoolingState(Noon, TimeSpan.FromMinutes(10))]);
    }

    /// <summary>
    /// Two ticks of the reminder of a grain, each in an activation of its own. They come from the test, because the
    /// shortest period of a reminder is one minute.
    /// </summary>
    private static async Task TickInTwoActivations(IAddressable grain)
    {
        var period = TimeSpan.FromMinutes(10);

        await grain.AsReference<IRemindable>().ReceiveReminder("tick", new TickStatus(Noon, period, Noon));
        await grain.AsReference<IGrainManagementExtension>().DeactivateOnIdle();
        await grain.AsReference<IRemindable>().ReceiveReminder("tick", new TickStatus(Noon, period, Noon.Add(period)));
    }

    private async Task<IEnumerable<(string Name, TimeSpan Period)>> RemindersOf(IAddressable grain)
    {
        var reminders = fixture.Cluster.GetSiloServiceProvider().GetRequiredService<IReminderTable>();
        var rows = await reminders.ReadRows(grain.GetGrainId());

        return rows.Reminders.Select(static row => (row.ReminderName, row.Period));
    }
}
