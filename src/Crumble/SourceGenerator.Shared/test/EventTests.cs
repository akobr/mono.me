using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>What an event keeps on each host: the input, the context, and whether it waits for its crumb.</summary>
public sealed class EventTests : IAsyncDisposable
{
    private readonly Application _application = new();

    private Checkpoint Checkpoint => _application.Checkpoint;

    public ValueTask DisposeAsync() => _application.DisposeAsync();

    [Fact]
    public void The_registry_has_the_events_as_they_are_declared()
    {
        var registry = _application.Get<IEventRegistry>();

        var time = registry.GetEvents<TimeEventAttribute, DateTime>().ShouldHaveSingleItem();
        time.CrumbKey.ShouldBe(CrumbKeys.EventCrumbs.Timed);
        time.Event.Cron.ShouldBe("0 6 * * 1");
        time.Event.TimeZone.ShouldBe("Europe/Prague");

        registry.GetEvents<MessageEventAttribute, MessageModel>()
            .Select(static model => (model.CrumbKey, model.Event.QueueKey))
            .ShouldBe(
                [
                    (CrumbKeys.EventCrumbs.Messaged, null),
                    (CrumbKeys.EventCrumbs.Texted, "texts"),
                    (CrumbKeys.EventCrumbs.Broken, "broken"),
                    (CrumbKeys.EventCrumbs.NamedTwice, "twice"),
                    (CrumbKeys.EventCrumbs.NamedTwice, "twice"),
                ],
                ignoreOrder: true);

        registry.GetEvents<VolumeEventAttribute, string>()
            .Select(static model => (model.CrumbKey, model.Event.VolumeKey, model.Event.PathFilter))
            .ShouldBe(
                [(CrumbKeys.EventCrumbs.Filed, "invoices", "in/*.json"), (CrumbKeys.EventCrumbs.FiledByDefault, null, null)],
                ignoreOrder: true);
    }

    [Fact]
    public async Task A_time_event_starts_its_crumb_and_does_not_wait_for_it()
    {
        var due = new DateTime(2027, 1, 4, 5, 0, 0, DateTimeKind.Utc);

        await _application.Events.RaiseTime(due);

        // the checkpoint is still closed, so the crumb has not ended
        (await Checkpoint.NextArrival()).ShouldBe(due);
        await ShouldReport(EventKeys.Time, $"{CrumbKeys.EventCrumbs.Timed}/2027-01-04T05:00:00.0000000Z");
    }

    [Fact]
    public async Task A_volume_event_starts_its_crumb_in_its_volume_and_does_not_wait_for_it()
    {
        await _application.Events.RaiseVolume("invoices", "in/a.json");

        (await Checkpoint.NextArrival()).ShouldBe("in/a.json");
        var report = await ShouldReport(EventKeys.Volume, "invoices/in/a.json");
        report.Properties[VolumeKeys.PropertyName].ShouldBe("invoices");
    }

    [Fact]
    public async Task A_volume_event_without_a_volume_is_for_the_default_one()
    {
        await _application.Events.RaiseVolume(VolumeKeys.Default, "a.txt");

        (await Checkpoint.NextArrival()).ShouldBe("a.txt");
        await ShouldReport(EventKeys.Volume, "default/a.txt");
    }

    [Fact]
    public async Task A_crumb_with_two_events_for_one_message_runs_once()
    {
        Checkpoint.Open();

        // it ends after all runs of the message
        await _application.Events.RaiseMessage("twice", new MessageModel { MessageId = "m-4", MessageText = "hello" });

        (await Checkpoint.NextArrival()).ShouldBe("hello");
        Checkpoint.MoreArrivals.ShouldBe(0);
    }

    [Fact]
    public async Task A_message_event_waits_for_its_crumb()
    {
        var message = new MessageModel { MessageId = "m-1", MessageText = "hello" };

        var raised = _application.Events.RaiseMessage(EventKeys.DefaultQueueKey, message);

        (await Checkpoint.NextArrival()).ShouldBe(message);
        raised.IsCompleted.ShouldBeFalse();
        await ShouldReport(EventKeys.Message, "messages/m-1");
        await raised;
    }

    [Fact]
    public async Task A_crumb_that_takes_a_text_gets_the_one_of_the_message()
    {
        var raised = _application.Events.RaiseMessage("texts", new MessageModel { MessageId = "m-2", MessageText = "hello" });

        (await Checkpoint.NextArrival()).ShouldBe("hello");
        await ShouldReport(EventKeys.Message, "texts/m-2");
        await raised;
    }

    [Fact]
    public async Task A_message_event_fails_with_its_crumb()
    {
        var message = new MessageModel { MessageId = "m-3", MessageText = "no stock" };

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => _application.Events.RaiseMessage("broken", message));

        failure.Message.ShouldBe("no stock");
    }

    /// <summary>Lets the crumb go on, and checks that it ran under the context of its event.</summary>
    private async Task<ContextReport> ShouldReport(string type, string id)
    {
        Checkpoint.Open();
        var report = await Checkpoint.NextReport();
        report.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
        report.Properties[EventKeys.TypePropertyName].ShouldBe(type);
        report.Properties[EventKeys.IdPropertyName].ShouldBe(id);
        return report;
    }
}
