#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The deliveries over the container events (spec 424-49, sections 8.4 and 9): the signals after real appends, the pages
// read from the real log (segments of several events split across pages), the cursors of a webhook and of Event Grid
// written with their ETags, a retry kept in the cursor, a second worker's write that stops the first, the first signals
// in either order, and the cursors of the views an update leaves out. The queue and the receivers are in memory. Every
// test has its own project.
public class ChangeEventDeliveryTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Organization = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string Url = "https://hooks.example.com/services/T000/secret-token";

    private static readonly AuditActor Ada = AuditActor.Account("user_deliveries", "Ada");

    private readonly Queue _queue = new();
    private readonly Receiver _receiver = new();
    private readonly ChangeEventsOptions _options = new()
    {
        Enabled = true,
        Webhooks = { MaxEventsPerDelivery = 4 },
        EventGrid = { Endpoint = "https://topic.westeurope-1.eventgrid.azure.net/api/events" },
    };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IWebhookEndpointStore Endpoints => Context.Services.GetRequiredService<IWebhookEndpointStore>();

    private IChangeEventCursorStore Cursors => Context.Services.GetRequiredService<IChangeEventCursorStore>();

    private WebhookService Webhooks => Context.Services.GetRequiredService<WebhookService>();

    [Fact]
    public async Task TheEventsOfRealAppends_ReachTheWebhookAndEventGrid_PageByPage()
    {
        var project = NewProject("pages");
        var webhook = await Webhooks.CreateAsync(Organization, project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var log = Log();

        // three records of three events: pages of four split them
        var first = await AppendAsync(log, project, Record(project, 3), Record(project, 3));
        await Signals().SignalAsync(first, Cancellation);
        var second = await AppendAsync(log, project, Record(project, 3));
        await Signals().SignalAsync(second, Cancellation);

        await DrainAsync(Deliverer(log));

        _receiver.Webhook.Select(request => request.MessageId).Should().Equal(
            $"msg_{webhook.Id}_{View}_1_4",
            $"msg_{webhook.Id}_{View}_5_8",
            $"msg_{webhook.Id}_{View}_9_9");
        _receiver.EventGrid.Select(page => page.Count).Should().Equal(4, 4, 1);
        _receiver.EventGrid.SelectMany(page => page).Select(change => change.Sequence)
            .Should().Equal(Enumerable.Range(1, 9).Select(sequence => ChangeEventSequence.Format(sequence)));

        (await Cursors.GetAsync(ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View), Cancellation))!.DeliveredThrough.Should().Be(9);
        (await Cursors.GetAsync(ChangeEventCursorKey.EventGrid(Organization, project, View), Cancellation))!.DeliveredThrough.Should().Be(9);
    }

    [Fact]
    public async Task AFailedAttempt_KeepsItsRetryInTheCursor_AndTheRetryDelivers()
    {
        var project = NewProject("retry");
        var webhook = await Webhooks.CreateAsync(Organization, project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var log = Log();
        var group = await AppendAsync(log, project, Record(project, 2));
        _receiver.Next = new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 503, "The receiver answered 503.");

        var outcome = await Deliverer(log).DeliverAsync(ChangeEventDeliveryMessage.ForWebhook(Organization, project, View, webhook.Id, 1, group.Append.Head), Cancellation);

        outcome.Should().Be(ChangeEventDeliveryOutcome.RetryScheduled);
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        var cursor = (await Cursors.GetAsync(key, Cancellation))!;
        cursor.Attempt.Should().Be(1);
        cursor.RetryAt.Should().NotBeNull();
        cursor.DeliveredThrough.Should().Be(0);
        (await Endpoints.GetAsync(Organization, project, webhook.Id, Cancellation))!.LastFailure!.Status.Should().Be(503);

        var retry = _queue.Sent.Should().ContainSingle().Subject;
        retry.Message.Attempt.Should().Be(1);
        _queue.Sent.Clear();

        (await Deliverer(log).DeliverAsync(retry.Message, Cancellation)).Should().Be(ChangeEventDeliveryOutcome.Delivered);
        cursor = (await Cursors.GetAsync(key, Cancellation))!;
        cursor.Should().BeEquivalentTo(new ChangeEventCursor { Key = key, DeliveredThrough = 2 }, options => options.Excluding(stored => stored.ETag));
        _receiver.Webhook.Select(request => request.MessageId).Should().Equal($"msg_{webhook.Id}_{View}_1_2", $"msg_{webhook.Id}_{View}_1_2");
    }

    [Fact]
    public async Task AWorkerThatReadTheCursorBeforeAnotherMovedIt_StopsAtItsWrite()
    {
        var project = NewProject("race");
        var webhook = await Webhooks.CreateAsync(Organization, project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var log = Log();
        var group = await AppendAsync(log, project, Record(project, 1));
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        var stale = await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key }, Cancellation);
        (await Cursors.TrySaveAsync(stale! with { DeliveredThrough = 0, Attempt = 0 }, Cancellation)).Should().NotBeNull();

        (await Cursors.TrySaveAsync(stale! with { DeliveredThrough = 1 }, Cancellation)).Should().BeNull("the ETag of its read is gone");

        // a delivery reads the cursor anew and goes on
        (await Deliverer(log).DeliverAsync(ChangeEventDeliveryMessage.ForWebhook(Organization, project, View, webhook.Id, 1, group.Append.Head), Cancellation))
            .Should().Be(ChangeEventDeliveryOutcome.Delivered);
    }

    // The later group's signal comes first: it stores the cursor at its events, and the earlier one lowers it.
    [Fact]
    public async Task TheFirstSignalsInEitherOrder_LoseNothing()
    {
        var project = NewProject("order");
        var webhook = await Webhooks.CreateAsync(Organization, project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var log = Log();
        var first = await AppendAsync(log, project, Record(project, 2));
        var second = await AppendAsync(log, project, Record(project, 2));
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);

        (await Deliverer(log).DeliverAsync(ChangeEventDeliveryMessage.ForWebhook(Organization, project, View, webhook.Id, 3, second.Append.Head), Cancellation))
            .Should().Be(ChangeEventDeliveryOutcome.Delivered);
        (await Deliverer(log).DeliverAsync(ChangeEventDeliveryMessage.ForWebhook(Organization, project, View, webhook.Id, 1, first.Append.Head), Cancellation))
            .Should().Be(ChangeEventDeliveryOutcome.Delivered);

        _receiver.Webhook.Select(request => request.MessageId).Should().Equal($"msg_{webhook.Id}_{View}_3_4", $"msg_{webhook.Id}_{View}_1_2");
        var cursor = (await Cursors.GetAsync(key, Cancellation))!;
        cursor.StartedAfter.Should().Be(0);
        cursor.DeliveredThrough.Should().Be(2);
    }

    // A view the webhook no longer takes loses its cursor: taken again, it starts at its next signal.
    [Fact]
    public async Task AViewLeftOutOfAWebhook_LosesItsCursor()
    {
        var project = NewProject("views");
        var webhook = await Webhooks.CreateAsync(Organization, project, new WebhookCreate { Url = Url, Views = [View, "staging"] }, Ada, Cancellation);
        var kept = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        var left = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, "staging");
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = kept, DeliveredThrough = 3 }, Cancellation)).Should().NotBeNull();
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = left, DeliveredThrough = 3 }, Cancellation)).Should().NotBeNull();

        await Webhooks.UpdateAsync(Organization, project, webhook.Id, new WebhookUpdate { Views = [View] }, Ada, Cancellation);

        (await Cursors.GetAsync(kept, Cancellation)).Should().NotBeNull();
        (await Cursors.GetAsync(left, Cancellation)).Should().BeNull();
    }

    private static string NewProject(string name) => $"dlv-{name}-{Guid.NewGuid().ToString("N")[..8]}";

    private static ChangeRecord Record(string project, int count)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(DateTimeOffset.UtcNow),
            Organization = Organization,
            Project = project,
            View = View,
            Time = DateTimeOffset.UtcNow,
            Changes = [.. Enumerable.Range(0, count).Select(index => ChangeEntry.ForAnnotation($"rst.deliveries{index}", ChangeOperations.Updated, ChangeCause.Direct))],
        };
    }

    private static async Task<ChangeEventAppendedGroup> AppendAsync(CosmosChangeEventLog log, string project, params ChangeRecord[] records)
    {
        var append = await log.AppendAsync(Organization, project, View, records, Cancellation);
        return new ChangeEventAppendedGroup(Organization, project, View, records, append);
    }

    private CosmosChangeEventLog Log()
    {
        return new CosmosChangeEventLog(Context.Services.GetRequiredService<IContainerRepositoryProvider>(), Options.Create(_options));
    }

    private ChangeEventDeliverySignals Signals() => new(Endpoints, _queue, Options.Create(_options));

    private ChangeEventDeliverer Deliverer(CosmosChangeEventLog log)
    {
        return new ChangeEventDeliverer(Endpoints, Cursors, log, _queue, Webhooks, _receiver, Options.Create(_options), _receiver);
    }

    // Runs the messages sent until none is left, as the queue would (without its delays).
    private async Task DrainAsync(ChangeEventDeliverer deliverer)
    {
        for (var round = 0; round < 20 && _queue.Sent.Count > 0; round++)
        {
            var sent = _queue.Sent.ToList();
            _queue.Sent.Clear();

            foreach (var (message, _) in sent)
            {
                await deliverer.DeliverAsync(message, Cancellation);
            }
        }

        _queue.Sent.Should().BeEmpty();
    }

    private sealed class Queue : IChangeEventDeliveryQueue
    {
        public List<(ChangeEventDeliveryMessage Message, TimeSpan Delay)> Sent { get; } = [];

        public Task SendAsync(ChangeEventDeliveryMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
        {
            Sent.Add((message, delay));
            return Task.CompletedTask;
        }
    }

    // The webhook's receiver and the topic: delivered, unless Next says otherwise once.
    private sealed class Receiver : IWebhookSender, IChangeEventGridSink
    {
        public List<WebhookRequest> Webhook { get; } = [];

        public List<IReadOnlyList<ChangeCloudEvent>> EventGrid { get; } = [];

        public ChangeEventSendResult? Next { get; set; }

        public Task<ChangeEventSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
        {
            Webhook.Add(request);
            return Task.FromResult(Take());
        }

        public Task<ChangeEventSendResult> SendAsync(IReadOnlyList<ChangeCloudEvent> events, CancellationToken cancellationToken = default)
        {
            EventGrid.Add(events);
            return Task.FromResult(Take());
        }

        private ChangeEventSendResult Take()
        {
            var result = Next ?? ChangeEventSendResult.Delivered(200);
            Next = null;
            return result;
        }
    }
}
