using System.Reflection;
using System.Security.Cryptography;
using System.Text;

using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The delivery functions (spec 424-49, sections 8.4 and 9): a message of the delivery queue runs the deliverer (headers and
// both signatures during a rotation's grace, the retry schedule), one that is not valid is dropped, nothing runs while the
// feature is off, a failure of the platform fails the invocation (also a mapped one, wrapped) and never counts against
// the webhook, and the poison function sends a poisoned message once more an hour later, marked Recovered, and drops one
// that was recovered already.
public class ChangeEventDeliveryFunctionsTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string View = "default";
    private const string Url = "https://hooks.example.com/services/T000/B000/secret-token";

    private static readonly AuditActor Ada = AuditActor.Account("user-ada", "Ada");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly InMemoryWebhookEndpointStore _endpoints = new();
    private readonly InMemoryChangeEventCursorStore _cursors = new();
    private readonly InMemoryChangeEventLog _log = new();
    private readonly RecordingQueue _queue = new();
    private readonly RecordingSender _sender = new();
    private readonly Base64ValueProtector _protector = new();
    private readonly CapturingLogger<ChangeEventDeliveryFunctions> _logger = new();
    private readonly ChangeEventsOptions _options = new() { Enabled = true };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeliverChangeEvents_PostsThePageWithBothSignaturesDuringTheGrace()
    {
        var created = await Webhooks().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var rotated = await Webhooks().RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);
        _log.Add(Organization, Project, View, "annotation.updated", "rst.billing");
        var head = _log.Add(Organization, Project, View, "keyvalue.changed", "db.password");

        await Functions().DeliverChangeEvents(Signal(created.Id, head).ToJson(), Cancellation);

        var request = _sender.Requests.ShouldHaveSingleItem();
        request.Url.ShouldBe(Url);
        request.MessageId.ShouldBe($"msg_{created.Id}_{View}_1_2");
        request.Timestamp.ShouldBe(_time.GetUtcNow().ToUnixTimeSeconds());
        request.Signature.Split(' ').ShouldBe(
        [
            Sign(rotated.Secret, request),
            Sign(created.Secret, request),
        ]);
        _cursors.Single().DeliveredThrough.ShouldBe(2);
    }

    [Fact]
    public async Task DeliverChangeEvents_AFailingReceiver_GetsItsRetryLater()
    {
        var created = await Webhooks().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var head = _log.Add(Organization, Project, View, "annotation.updated", "rst.billing");
        _sender.Result = new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500.");

        await Functions().DeliverChangeEvents(Signal(created.Id, head).ToJson(), Cancellation);

        var retry = _queue.Sent.ShouldHaveSingleItem();
        retry.Delay.ShouldBe(TimeSpan.FromSeconds(30));
        retry.Message.Attempt.ShouldBe(1);
        _endpoints.All.Single().LastFailure!.Status.ShouldBe(500);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{ "Organization": "northwind", "Project": "crm", "View": "default", "Sink": "Webhook", "Through": 1 }""")]
    public async Task DeliverChangeEvents_AMessageThatIsNotValid_IsDropped(string message)
    {
        await Functions().DeliverChangeEvents(message, Cancellation);

        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Error);
        _sender.Requests.ShouldBeEmpty();
        _endpoints.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeliverChangeEvents_WhileTheFeatureIsOff_DoesNothing()
    {
        _options.Enabled = false;

        await Functions().DeliverChangeEvents(Signal(Guid.NewGuid().ToString("N"), 1).ToJson(), Cancellation);

        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
        _endpoints.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeliverChangeEvents_AFailureOfThePlatform_FailsTheInvocation_AndCountsNothingAgainstTheWebhook()
    {
        var created = await Webhooks().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var head = _log.Add(Organization, Project, View, "annotation.updated", "rst.billing");
        _cursors.Failure = new FeatureNotConfiguredException("The container events does not exist.", ErrorCodes.ChangeEventsNotConfigured);

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Functions().DeliverChangeEvents(Signal(created.Id, head).ToJson(), Cancellation));

        exception.InnerException.ShouldBeOfType<FeatureNotConfiguredException>();
        _sender.Requests.ShouldBeEmpty();
        _endpoints.All.Single().FailedDeliveries.ShouldBe(0);
        _endpoints.All.Single().LastFailure.ShouldBeNull();

        // any other failure reaches the host as it is
        _cursors.Failure = new TimeoutException("Cosmos DB did not answer.");
        await Should.ThrowAsync<TimeoutException>(() => Functions().DeliverChangeEvents(Signal(created.Id, head).ToJson(), Cancellation));
    }

    [Fact]
    public async Task RecoverChangeEventDeliveries_SendsTheMessageOnceMoreAnHourLater_MarkedRecovered()
    {
        var poisoned = Signal("0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", 7) with { Attempt = 3, Behind = 2 };

        await Functions().RecoverChangeEventDeliveries(poisoned.ToJson(), Cancellation);

        var sent = _queue.Sent.ShouldHaveSingleItem();
        sent.Message.ShouldBe(poisoned with { Recovered = true, Behind = 0 });
        sent.Delay.ShouldBe(TimeSpan.FromHours(1));
        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    public async Task RecoverChangeEventDeliveries_DropsARecoveredMessage_AndOneThatIsNotValid()
    {
        var recovered = Signal("0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", 7) with { Recovered = true };

        await Functions().RecoverChangeEventDeliveries(recovered.ToJson(), Cancellation);
        await Functions().RecoverChangeEventDeliveries("{", Cancellation);

        _queue.Sent.ShouldBeEmpty();
        var entries = _logger.Entries.ToList();
        entries.Count.ShouldBe(2);
        entries.ShouldAllBe(entry => entry.Level == LogLevel.Error);
        entries[0].Message.ShouldContain("failed again after its recovery");
        entries[0].Message.ShouldContain("\"Recovered\":true", Case.Sensitive, "the message is logged, to be put back by hand");
    }

    [Theory]
    [InlineData(nameof(ChangeEventDeliveryFunctions.DeliverChangeEvents), "change-event-deliveries")]
    [InlineData(nameof(ChangeEventDeliveryFunctions.RecoverChangeEventDeliveries), "change-event-deliveries-poison")]
    public void TheFunctions_ListenToTheDeliveryQueues(string function, string queue)
    {
        var method = typeof(ChangeEventDeliveryFunctions).GetMethod(function)!;

        method.GetCustomAttribute<FunctionAttribute>()!.Name.ShouldBe(function);
        method.GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<QueueTriggerAttribute>())
            .OfType<QueueTriggerAttribute>()
            .ShouldHaveSingleItem()
            .QueueName.ShouldBe(queue);
    }

    private static ChangeEventDeliveryMessage Signal(string webhookId, long through)
    {
        return ChangeEventDeliveryMessage.ForWebhook(Organization, Project, View, webhookId, 1, through);
    }

    private static string Sign(string secret, WebhookRequest request)
    {
        WebhookSecrets.TryGetKey(secret, out var key).ShouldBeTrue();
        var content = Encoding.UTF8.GetBytes($"{request.MessageId}.{request.Timestamp}.").Concat(request.Body.ToArray()).ToArray();
        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, content));
    }

    private WebhookService Webhooks()
    {
        return new WebhookService(_endpoints, _cursors, _protector, new FixedKeyValuePolicies(), Options.Create(_options), timeProvider: _time);
    }

    private ChangeEventDeliveryFunctions Functions()
    {
        var options = Options.Create(_options);
        var deliverer = new ChangeEventDeliverer(_endpoints, _cursors, _log, _queue, Webhooks(), _sender, options, timeProvider: _time);
        return new ChangeEventDeliveryFunctions(deliverer, _queue, options, _logger);
    }

    private sealed class RecordingQueue : IChangeEventDeliveryQueue
    {
        public List<(ChangeEventDeliveryMessage Message, TimeSpan Delay)> Sent { get; } = [];

        public Task SendAsync(ChangeEventDeliveryMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
        {
            Sent.Add((message, delay));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSender : IWebhookSender
    {
        public List<WebhookRequest> Requests { get; } = [];

        public ChangeEventSendResult Result { get; set; } = ChangeEventSendResult.Delivered(200);

        public Task<ChangeEventSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(Result);
        }
    }
}
