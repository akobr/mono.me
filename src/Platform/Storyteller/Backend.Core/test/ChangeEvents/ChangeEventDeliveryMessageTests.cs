using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The messages of the delivery queue: their JSON round trip, the messages refused, and the waits of the retries.
public class ChangeEventDeliveryMessageTests
{
    private const string WebhookId = "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b";

    [Fact]
    public void AMessage_SurvivesItsJson()
    {
        var webhook = ChangeEventDeliveryMessage.ForWebhook("northwind", "crm", "default", WebhookId, 3, 7) with { Attempt = 2, Behind = 1, Recovered = true };
        var eventGrid = ChangeEventDeliveryMessage.ForEventGrid("northwind", "crm", "default", 1, 7);

        ChangeEventDeliveryMessage.TryParse(webhook.ToJson(), out var parsed).ShouldBeTrue();
        parsed.ShouldBe(webhook);
        ChangeEventDeliveryMessage.TryParse(eventGrid.ToJson(), out parsed).ShouldBeTrue();
        parsed.ShouldBe(eventGrid);

        webhook.ToJson().ShouldContain("\"Sink\":\"Webhook\"");
        eventGrid.ToJson().ShouldNotContain("WebhookId");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "Webhook", "Through": 1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "Webhook", "WebhookId": "not-a-webhook", "Through": 1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "WebhookId": "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "Through": 1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "Smoke", "Through": 1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 0 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 3, "From": 4 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 3, "Attempt": -1 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 3, "Attempt": 10 }""")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "EventGrid", "Through": 3, "Behind": 13 }""")]
    public void TryParse_RefusesAMessageThatIsNotOne(string? json)
    {
        ChangeEventDeliveryMessage.TryParse(json, out var message).ShouldBeFalse();
        message.ShouldBeNull();
    }

    [Fact]
    public void GetRetryDelay_FollowsTheSchedule_AndKeepsItsLastWait()
    {
        Enumerable.Range(1, 9).Select(ChangeEventDeliveryMessage.GetRetryDelay).ShouldBe(
        [
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(3),
            TimeSpan.FromHours(6),
            TimeSpan.FromHours(12),
            TimeSpan.FromHours(12),
        ]);
        ChangeEventDeliveryMessage.RetryDelays.Aggregate(TimeSpan.Zero, (sum, delay) => sum + delay).ShouldBeLessThan(TimeSpan.FromHours(ChangeEventsOptions.MinEventRetentionHours));
        Should.Throw<ArgumentOutOfRangeException>(() => ChangeEventDeliveryMessage.GetRetryDelay(0));
    }
}
