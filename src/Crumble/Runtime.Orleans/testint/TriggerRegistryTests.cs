using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The triggers that the generated <c>AddCrumbs()</c> puts into the registry, and that each one runs its crumb.</summary>
public class TriggerRegistryTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    private IServiceProvider Client => fixture.Cluster.ServiceProvider;

    private IActionRegistry Registry => Client.GetRequiredService<IActionRegistry>();

    [Fact]
    public void The_registry_has_the_time_triggers_of_the_crumbs()
    {
        Registry.GetActions<TimeActionAttribute, DateTime>()
            .Select(static model => (model.CrumbKey, model.Action.Cron, model.Action.TimeZone))
            .ShouldBe(
            [
                (CrumbKeys.ScheduledCrumbs.EveryFiveMinutes, "*/5 * * * *", null),
                (CrumbKeys.ScheduledCrumbs.NightlyInNewYork, "30 2 * * *", "America/New_York"),
                (CrumbKeys.ScheduledCrumbs.Slow, "0 * * * *", null),
                (CrumbKeys.TriggeredCrumbs.Timed, "*/5 * * * *", "Europe/Stockholm"),
                (CrumbKeys.TriggeredCrumbs.Timed, "0 12 * * 1", null),
            ]);
    }

    [Fact]
    public void The_registry_has_the_message_triggers_of_the_crumbs()
    {
        Registry.GetActions<MessageActionAttribute, MessageModel>()
            .Select(static model => (model.CrumbKey, model.Action.QueueKey))
            .ShouldBe(
            [
                (CrumbKeys.TriggeredCrumbs.Texted, "orders"),
                (CrumbKeys.TriggeredCrumbs.Messaged, null),
            ]);
    }

    [Fact]
    public void The_registry_has_the_volume_triggers_of_the_crumbs()
    {
        Registry.GetActions<VolumeActionAttribute, string>()
            .Select(static model => (model.CrumbKey, model.Action.VolumeKey, model.Action.PathFilter))
            .ShouldBe(
            [
                (CrumbKeys.TriggeredCrumbs.Filed, "invoices", "in/*.json"),
                (CrumbKeys.TriggeredCrumbs.Filed, "receipts", "**/*.pdf"),
            ]);
    }

    [Fact]
    public async Task Each_trigger_runs_its_crumb_with_the_input()
    {
        var occurrence = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Utc);
        var forText = new MessageModel { MessageId = "1", MessageText = "as text" };
        var forModel = new MessageModel { MessageId = "2", MessageText = "as a model" };

        await RunEach<TimeActionAttribute, DateTime>(occurrence, occurrence.AddHours(1));
        await RunEach<MessageActionAttribute, MessageModel>(forText, forModel);
        await RunEach<VolumeActionAttribute, string>("in/1.json", "2.pdf");

        // the crumbs have more inputs than these: the scheduler of another test runs one of them too
        object[] expected = [occurrence, occurrence.AddHours(1), "as text", forModel, "in/1.json", "2.pdf"];
        await WaitForInputs(expected);
        expected.ShouldBeSubsetOf(TriggeredCrumbs.Inputs);
    }

    [Fact]
    public void A_library_that_is_added_twice_has_each_trigger_once()
    {
        using var services = new ServiceCollection().AddCrumble().AddCrumbs().AddCrumbs().BuildServiceProvider();
        var registry = services.GetRequiredService<IActionRegistry>();

        registry.GetActions<TimeActionAttribute, DateTime>().Count().ShouldBe(5);
        registry.GetActions<MessageActionAttribute, MessageModel>().Count().ShouldBe(2);
        registry.GetActions<VolumeActionAttribute, string>().Count().ShouldBe(2);
    }

    /// <summary>A time trigger only starts its crumb, so its input can come later.</summary>
    private static async Task WaitForInputs(object[] expected)
    {
        var waiting = Stopwatch.StartNew();

        while (expected.Except(TriggeredCrumbs.Inputs).Any() && waiting.Elapsed < Rendezvous.Timeout)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Runs the triggers of <see cref="TriggeredCrumbs"/>, each with an input of its own.</summary>
    private async Task RunEach<TAction, TInput>(params TInput[] inputs)
        where TAction : ActionAttribute
    {
        var triggers = Registry.GetActions<TAction, TInput>()
            .Where(static trigger => trigger.CrumbKey.StartsWith($"{nameof(TriggeredCrumbs)}.", StringComparison.Ordinal))
            .ToArray();
        triggers.Length.ShouldBe(inputs.Length);

        foreach (var (trigger, input) in triggers.Zip(inputs))
        {
            await trigger.Executor(Client, input);
        }
    }
}
