using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Core.Internal;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// What the triggers need on a silo: the grains of time and volumes activate, register their reminder and keep their
/// state, and each silo polls its queues.
/// </summary>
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
    public async Task Each_silo_polls_the_queues_of_its_crumbs_from_its_start()
    {
        await WaitFor(static () => TriggerClusterFixture.Polls.Count >= 4);

        // two silos; "messages" is the queue of a trigger that names none
        TriggerClusterFixture.Polls.ShouldBe(["orders", "orders", "messages", "messages"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_crumbs_that_are_left_for_a_message_are_kept_until_they_are_cleared()
    {
        var progress = Grains.GetGrain<IMessageProgressGrain>("orders:1");
        (await progress.GetCrumbsLeft()).ShouldBeNull();

        await progress.SaveCrumbsLeft(["one", "two"]);

        // each call ends the activation, so this is what the storage has
        (await progress.GetCrumbsLeft()).ShouldBe(["one", "two"]);
        StateStore.ReadBy(progress).ShouldHaveSingleItem().ShouldBeOfType<MessageProgress>();

        // that no crumb is left is something else than a message that nothing is known of
        await progress.SaveCrumbsLeft([]);
        (await progress.GetCrumbsLeft()).ShouldBeEmpty();
        await progress.Clear();
        (await progress.GetCrumbsLeft()).ShouldBeNull();
    }

    [Fact]
    public async Task The_polling_of_each_volume_starts_with_the_silos_and_has_a_reminder()
    {
        foreach (var volume in new[] { "invoices", "receipts" })
        {
            (await RemindersOf(Grains.GetGrain<IVolumeActionPoolingGrain>($"VolumePooling:{volume}")))
                .ShouldBe([("VolumePooling", TimeSpan.FromMinutes(10))]);
        }
    }

    [Theory]
    [InlineData("invoices")]
    [InlineData("Pooling:invoices")]
    [InlineData("VolumePooling:")]
    public async Task A_polling_grain_refuses_a_key_without_its_prefix_or_its_source(string key)
    {
        var failure = await Should.ThrowAsync<Exception>(() => Grains.GetGrain<IVolumeActionPoolingGrain>(key).StartPooling());

        failure.ToString().ShouldContain($"The grain key must be 'VolumePooling:' followed by the key of a volume, but is '{key}'.");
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

    /// <summary>The timer, the storage and the crumbs are the real ones here, and only the volume is in memory.</summary>
    [Fact]
    public async Task The_polling_of_a_volume_goes_on_in_another_activation()
    {
        var volume = TriggerClusterFixture.Volume;
        var polling = Grains.GetGrain<IVolumeActionPoolingGrain>("VolumePooling:invoices");
        var started = StateStore.WrittenBy(polling).ShouldHaveSingleItem().ShouldBeOfType<VolumeActionPoolingState>();
        volume.Clock.Advance(TimeSpan.FromMinutes(5));
        volume.Put("in/a.json", "in/b.json", "in/c.json", "out/d.json");
        volume.Clock.Advance(TimeSpan.FromMinutes(5));
        var pages = 0;
        var secondPage = new TaskCompletionSource();
        volume.OnList = _ =>
        {
            if (++pages == 1)
            {
                return Task.CompletedTask;
            }

            secondPage.SetResult();
            throw new InvalidOperationException("storage");
        };

        await TickAsync(polling);
        await secondPage.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        volume.OnList = static _ => Task.CompletedTask;
        await polling.AsReference<IGrainManagementExtension>().DeactivateOnIdle();
        await TickAsync(polling);

        // the crumbs are only started, so they run in any order
        string[] paths = ["in/a.json", "in/b.json", "in/c.json"];
        await WaitFor(() => StateStore.WrittenBy(polling).Count() == 3 && paths.All(TriggeredCrumbs.Inputs.Contains));

        // what the second activation has from the storage
        var state = StateStore.ReadBy(polling).ShouldHaveSingleItem().ShouldBeOfType<VolumeActionPoolingState>();
        state.SweptUntil.ShouldBe(started.SweptUntil);
        var sweep = state.Sweep.ShouldNotBeNull();
        sweep.Prefixes.ShouldBe(["in/"]);
        sweep.ContinuationToken.ShouldBe("in/c.json");
        StateStore.WrittenBy(polling).Last().ShouldBe(new VolumeActionPoolingState(sweep.Until));
        TriggeredCrumbs.Inputs.OfType<string>().Where(static path => path.EndsWith(".json") && path != "in/1.json")
            .ShouldBe(paths, ignoreOrder: true);
    }

    private static Task TickAsync(IAddressable grain)
    {
        return grain.AsReference<IRemindable>().ReceiveReminder("tick", new TickStatus(Noon, TimeSpan.FromMinutes(10), Noon));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), patience.Token);
        }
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
