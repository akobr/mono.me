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
        var messageTriggers = Registry.GetActions<MessageActionAttribute, MessageModel>().ToArray();

        await Registry.GetActions<TimeActionAttribute, DateTime>().First().Executor(Client, occurrence);
        await messageTriggers[0].Executor(Client, forText);
        await messageTriggers[1].Executor(Client, forModel);
        await Registry.GetActions<VolumeActionAttribute, string>().First().Executor(Client, "in/1.json");

        // not all of them: the scheduler of another test runs the same crumb
        new object[] { occurrence, "as text", forModel, "in/1.json" }.ShouldBeSubsetOf(TriggeredCrumbs.Inputs);
    }
}
