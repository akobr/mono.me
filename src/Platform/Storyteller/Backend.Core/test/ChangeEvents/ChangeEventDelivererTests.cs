using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The deliveries of a view's events to webhooks and Event Grid over fakes (spec 424-49, sections 8.4 and 9): the signed
// page, the types and the actor, the cursor of a new webhook and its first signals in any order, the next pages, the stale
// and pending messages, the replica behind, the expired history, the retry schedule (queued before the cursor), the failed
// deliveries and the disabling, 410, the retries started over for a webhook enabled again or given a new URL, the pause
// after a timeout, the cursor another worker wrote first, and Event Grid's own cursor.
public class ChangeEventDelivererTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string View = "default";
    private const string Url = "https://hooks.example.com/services/T000/B000/secret-token?code=abc";

    private static readonly AuditActor Ada = AuditActor.Account("user-ada", "Ada");

    private static readonly ChangeActor Actor = new() { Kind = AuditActorKind.Account, Id = "user-ada", Via = "mcp", ViaClient = "claude-desktop" };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeWebhookEndpointStore _endpoints = new();
    private readonly FakeChangeEventCursorStore _cursors = new();
    private readonly FakeChangeEventLog _log = new();
    private readonly FakeChangeEventDeliveryQueue _queue = new();
    private readonly FakeValueProtector _protector = new();
    private readonly FakeKeyValuePolicies _policies = new();
    private readonly FakeWebhookSender _sender = new();
    private readonly FakeChangeEventGridSink _eventGrid = new();
    private readonly CapturingLogger<ChangeEventDeliverer> _logger = new();
    private readonly ChangeEventsOptions _options = new() { Enabled = true, EventGrid = { Endpoint = "https://topic.westeurope-1.eventgrid.azure.net/api/events" } };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASignal_PostsThePageSignedAsStandardWebhooks_AndMovesTheCursor()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"), KeyValue("db.password"), Annotation("rst.payroll"));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        var request = _sender.Requests.ShouldHaveSingleItem();
        request.Url.ShouldBe(Url);
        request.Host.ShouldBe("hooks.example.com");
        request.Fingerprint.ShouldBe(webhook.Fingerprint);
        request.MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_3");
        request.MessageId.ShouldNotContain(".");
        request.Timestamp.ShouldBe(_time.GetUtcNow().ToUnixTimeSeconds());
        request.ToString().ShouldNotContain("secret-token");

        // the signature of Standard Webhooks over the exact bytes sent, under the 32 bytes of the secret
        WebhookSecrets.TryGetKey(webhook.Secret, out var key).ShouldBeTrue();
        request.Signature.ShouldBe(ExpectedSignature(key, request.MessageId, request.Timestamp, request.Body.ToArray()));

        // the body is the watch's JSON of the events, as a list, without the actor (IncludeActor is off)
        var body = JsonNode.Parse(request.Body.Span)!.AsArray();
        body.Count.ShouldBe(3);
        body.Select(change => (string)change!["sequence"]!).ShouldBe([ChangeEventSequence.Format(1), ChangeEventSequence.Format(2), ChangeEventSequence.Format(3)]);
        body.ShouldAllBe(change => change!["data"]!["Actor"] == null);
        var watched = await WatchedAsync(2);
        JsonNode.DeepEquals(body[1], JsonSerializer.SerializeToNode(watched with { Data = watched.Data with { Actor = null } }, ChangeEventDeliveryJson.Options)).ShouldBeTrue();

        Cursor(webhook.Id).ShouldBe(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 3, ETag = Cursor(webhook.Id)!.ETag });
        _queue.Sent.ShouldBeEmpty("nothing waits after the signal's head");
    }

    [Fact]
    public async Task AWebhookWithIncludeActor_GetsTheActorWithoutViaClient()
    {
        var webhook = await CreateWebhookAsync(new WebhookCreate { Url = Url, IncludeActor = true });
        var head = await AppendAsync(Annotation("rst.billing"));

        await DeliverAsync(Signal(webhook.Id, 1, head));

        var actor = JsonNode.Parse(_sender.Requests.Single().Body.Span)!.AsArray().Single()!["data"]!["Actor"]!;
        ((string)actor["Kind"]!).ShouldBe("Account");
        ((string)actor["Id"]!).ShouldBe("user-ada");
        ((string)actor["Via"]!).ShouldBe("mcp");
        actor["ViaClient"].ShouldBeNull();
    }

    [Fact]
    public void PrepareForDelivery_NeverKeepsViaClient_AndDropsTheActorWhenNotTaken()
    {
        var record = new ChangeRecord
        {
            Id = ChangeRecordIds.New(_time.GetUtcNow()),
            Organization = Organization,
            Project = Project,
            View = View,
            Time = _time.GetUtcNow(),
            Actor = Actor,
            Changes = [Annotation("rst.billing"), KeyValue("db.password")],
        };
        var mapped = new ChangeEventMapper().Map(record);
        var events = new[] { mapped[0], mapped[1] with { Data = mapped[1].Data with { Actor = null } } };

        var withActor = ChangeEventDeliverer.PrepareForDelivery(events, includeActor: true);
        withActor[0].Data.Actor.ShouldBe(new ChangeEventActor { Kind = AuditActorKind.Account, Id = "user-ada", Via = "mcp" });
        withActor[1].Data.Actor.ShouldBeNull();
        withActor[0].Data.Operation.ShouldBe(mapped[0].Data.Operation);

        ChangeEventDeliverer.PrepareForDelivery(events, includeActor: false).ShouldAllBe(change => change.Data.Actor == null);
    }

    [Fact]
    public async Task TheWebhooksTypes_KeepTheirEvents_AndTheCursorPassesTheOthers()
    {
        var webhook = await CreateWebhookAsync(new WebhookCreate { Url = Url, Types = ["keyvalue"] });
        var head = await AppendAsync(Annotation("rst.billing"), KeyValue("db.password"), Annotation("rst.payroll"));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        var request = _sender.Requests.ShouldHaveSingleItem();
        request.MessageId.ShouldBe($"msg_{webhook.Id}_{View}_2_2");
        JsonNode.Parse(request.Body.Span)!.AsArray().Select(change => (string)change!["type"]!).ShouldBe(["net.42for.storyteller.keyvalue.changed"]);
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(3);
    }

    [Fact]
    public async Task APageWithoutAnEventOfTheTypes_OnlyMovesTheCursor()
    {
        var webhook = await CreateWebhookAsync(new WebhookCreate { Url = Url, Types = ["configuration.changed"] });
        var head = await AppendAsync(Annotation("rst.billing"), KeyValue("db.password"));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Skipped);

        _sender.Requests.ShouldBeEmpty();
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(2);
    }

    [Fact]
    public async Task AFirstDelivery_StartsAtTheSignalsEvents_NotAtTheHistory()
    {
        await AppendAsync(Annotation("rst.billing"), Annotation("rst.payroll"), Annotation("rst.hr"));
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.sales"), Annotation("rst.legal"));

        await DeliverAsync(Signal(webhook.Id, 4, head));

        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_4_5");
    }

    [Fact]
    public async Task MoreEventsThanAPage_AreDeliveredPageByPage()
    {
        _options.Webhooks.MaxEventsPerDelivery = 2;
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), Annotation("rst.d"), Annotation("rst.e"));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        var next = _queue.Take().ShouldHaveSingleItem();
        next.Delay.ShouldBe(TimeSpan.Zero, "the next page is signalled at once");
        next.Message.ShouldBe(Signal(webhook.Id, 3, head));

        await DeliverAsync(next.Message);
        await DrainAsync();

        _sender.Requests.Select(request => request.MessageId).ShouldBe(
        [
            $"msg_{webhook.Id}_{View}_1_2",
            $"msg_{webhook.Id}_{View}_3_4",
            $"msg_{webhook.Id}_{View}_5_5",
        ]);
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(5);
    }

    [Fact]
    public async Task AWebhookThatIsGoneDisabledOrWithoutTheView_DropsTheMessage()
    {
        var head = await AppendAsync(Annotation("rst.billing"));
        var disabled = await CreateWebhookAsync(new WebhookCreate { Url = Url, Enabled = false });
        var otherView = await CreateWebhookAsync(new WebhookCreate { Url = Url, Views = ["staging"] });

        (await DeliverAsync(Signal(disabled.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Dropped);
        (await DeliverAsync(Signal(otherView.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Dropped);
        (await DeliverAsync(Signal(Guid.NewGuid().ToString("N"), 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Dropped);

        _sender.Requests.ShouldBeEmpty();
        _cursors.Saves.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFailedAttempt_SchedulesARetry_AndNotesTheFailureWithoutCountingIt()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500."));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);

        var cursor = Cursor(webhook.Id)!;
        cursor.DeliveredThrough.ShouldBe(0);
        cursor.Attempt.ShouldBe(1);
        cursor.RetryAt.ShouldBe(_time.GetUtcNow() + TimeSpan.FromSeconds(30));

        var retry = _queue.Take().ShouldHaveSingleItem();
        retry.Delay.ShouldBe(TimeSpan.FromSeconds(30));
        retry.Message.ShouldBe(Signal(webhook.Id, 1, head) with { Attempt = 1 });

        var stored = _endpoints.Single();
        stored.FailedDeliveries.ShouldBe(0);
        stored.LastFailure.ShouldBe(new WebhookFailure { At = _time.GetUtcNow(), Status = 500, Message = "The receiver answered 500." });
        stored.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task ASignalWhileARetryWaits_LeavesTheEventsToTheRetry_AndOneAfterItsTimeDelivers()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.TimedOut, null, "The receiver did not answer within 10 seconds."));
        await DeliverAsync(Signal(webhook.Id, 1, head));
        _queue.Take();

        var later = await AppendAsync(Annotation("rst.payroll"));
        (await DeliverAsync(Signal(webhook.Id, 2, later))).ShouldBe(ChangeEventDeliveryOutcome.RetryPending);
        _sender.Requests.Count.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(31));
        (await DeliverAsync(Signal(webhook.Id, 2, later))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests[1].MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");

        // the retry that comes after it is stale
        (await DeliverAsync(Signal(webhook.Id, 1, head) with { Attempt = 1 })).ShouldBe(ChangeEventDeliveryOutcome.Stale);
        _sender.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ARetry_KeepsTheIdOfItsPage_AndANewTimestamp()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"), Annotation("rst.payroll"));
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 503, "The receiver answered 503."));
        await DeliverAsync(Signal(webhook.Id, 1, head));
        var retry = _queue.Take().Single();

        _time.Advance(retry.Delay);
        (await DeliverAsync(retry.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        _sender.Requests[1].MessageId.ShouldBe(_sender.Requests[0].MessageId);
        _sender.Requests[1].Timestamp.ShouldBe(_sender.Requests[0].Timestamp + 30);
        _sender.Requests[1].Signature.ShouldNotBe(_sender.Requests[0].Signature);
        Cursor(webhook.Id).ShouldBe(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 2, ETag = Cursor(webhook.Id)!.ETag });
    }

    [Fact]
    public async Task EveryAttemptFailing_FollowsTheSchedule_ThenCountsAFailedDeliveryAndMovesOn()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        var later = await AppendAsync(Annotation("rst.payroll"));
        _sender.Always = new ChangeEventSendResult(ChangeEventSendOutcome.Refused, null, "The host hooks.example.com has no public address.");
        var delays = new List<TimeSpan>();
        var message = Signal(webhook.Id, 1, head);

        for (var attempt = 1; attempt < 9; attempt++)
        {
            (await DeliverAsync(message)).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);
            var retry = _queue.Take().ShouldHaveSingleItem();
            retry.Message.Attempt.ShouldBe(attempt);
            delays.Add(retry.Delay);
            _time.Advance(retry.Delay);
            message = retry.Message;
        }

        delays.ShouldBe(
        [
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(3),
            TimeSpan.FromHours(6),
            TimeSpan.FromHours(12),
        ]);
        _endpoints.Single().FailedDeliveries.ShouldBe(0, "an attempt is not a failed delivery");

        // the ninth attempt is the last: the page is passed, and the events that came meanwhile are signalled
        (await DeliverAsync(message)).ShouldBe(ChangeEventDeliveryOutcome.Failed);
        _sender.Requests.Count.ShouldBe(9);
        Cursor(webhook.Id).ShouldBe(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 1, ETag = Cursor(webhook.Id)!.ETag });

        var stored = _endpoints.Single();
        stored.FailedDeliveries.ShouldBe(1);
        stored.Enabled.ShouldBeTrue();
        stored.LastFailure!.Message.ShouldBe("The host hooks.example.com has no public address.");
        stored.LastFailure.Status.ShouldBeNull();

        var next = _queue.Take().ShouldHaveSingleItem();
        next.Message.ShouldBe(Signal(webhook.Id, 2, later));
        next.Delay.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task FailedDeliveriesInARow_DisableTheWebhook_AndADeliveredPageClearsThem()
    {
        _options.Webhooks.MaxAttempts = 1;
        _options.Webhooks.DisableAfterFailedDeliveries = 2;
        var webhook = await CreateWebhookAsync();
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500."));

        (await DeliverAsync(Signal(webhook.Id, 1, await AppendAsync(Annotation("rst.a"))))).ShouldBe(ChangeEventDeliveryOutcome.Failed);
        _endpoints.Single().FailedDeliveries.ShouldBe(1);

        // a delivered page clears the count
        (await DeliverAsync(Signal(webhook.Id, 2, await AppendAsync(Annotation("rst.b"))))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _endpoints.Single().FailedDeliveries.ShouldBe(0);
        _endpoints.Single().LastFailure.ShouldNotBeNull("the last failure stays as a record");

        _sender.Always = new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 502, "The receiver answered 502.");
        (await DeliverAsync(Signal(webhook.Id, 3, await AppendAsync(Annotation("rst.c"))))).ShouldBe(ChangeEventDeliveryOutcome.Failed);
        (await DeliverAsync(Signal(webhook.Id, 4, await AppendAsync(Annotation("rst.d"))))).ShouldBe(ChangeEventDeliveryOutcome.Failed);

        var stored = _endpoints.Single();
        stored.Enabled.ShouldBeFalse();
        stored.FailedDeliveries.ShouldBe(2);
        stored.DisabledReason.ShouldBe("2 deliveries in a row failed.");
        stored.LastFailure!.Status.ShouldBe(502);
        _queue.Sent.ShouldBeEmpty();

        // a disabled webhook takes no more deliveries
        (await DeliverAsync(Signal(webhook.Id, 5, await AppendAsync(Annotation("rst.e"))))).ShouldBe(ChangeEventDeliveryOutcome.Dropped);
    }

    [Fact]
    public async Task Gone_DisablesTheWebhook_AndKeepsThePage()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Gone, 410, "The receiver answered 410 Gone."));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Disabled);

        var stored = _endpoints.Single();
        stored.Enabled.ShouldBeFalse();
        stored.DisabledReason.ShouldBe("The receiver answered 410 Gone.");
        stored.LastFailure!.Status.ShouldBe(410);
        _queue.Sent.ShouldBeEmpty();

        // the first delivery stored the cursor before its post: the page that got 410 is the first once enabled again
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(0);
        await Webhooks().UpdateAsync(Organization, Project, webhook.Id, new WebhookUpdate { Enabled = true }, Ada, Cancellation);
        var later = await AppendAsync(Annotation("rst.payroll"));

        (await DeliverAsync(Signal(webhook.Id, 2, later))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests[1].MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");
    }

    [Fact]
    public async Task AReplicaBehind_SendsTheMessageAgainShortlyWithoutAFailure_AndGivesUpAfterAWhile()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"), Annotation("rst.payroll"));
        _log.HideNewest(Organization, Project, View, 1);

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Behind);

        _sender.Requests.ShouldBeEmpty();
        _cursors.Saves.ShouldHaveSingleItem().DeliveredThrough.ShouldBe(0, "only the start of the new cursor is stored");
        var again = _queue.Take().ShouldHaveSingleItem();
        again.Delay.ShouldBe(TimeSpan.FromSeconds(5));
        again.Message.ShouldBe(Signal(webhook.Id, 1, head) with { Behind = 1 });

        (await DeliverAsync(again.Message with { Behind = ChangeEventDeliveryMessage.MaxBehind })).ShouldBe(ChangeEventDeliveryOutcome.BehindGaveUp);
        _queue.Sent.ShouldBeEmpty();

        _log.HideNewest(Organization, Project, View, 0);
        (await DeliverAsync(again.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");
    }

    [Fact]
    public async Task ExpiredHistory_CountsAFailedDelivery_AndMovesTheCursorToTheOldestEventKept()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), Annotation("rst.d"));
        _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 1 });
        _log.Expire(Organization, Project, View, through: 2);

        (await DeliverAsync(Signal(webhook.Id, 4, head))).ShouldBe(ChangeEventDeliveryOutcome.Expired);

        _sender.Requests.ShouldBeEmpty();
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(2);
        var stored = _endpoints.Single();
        stored.FailedDeliveries.ShouldBe(1);
        stored.LastFailure!.Message.ShouldBe("The events 2 to 2 of the view default expired before they were delivered.");

        // the events kept are signalled at once
        var next = _queue.Take().ShouldHaveSingleItem();
        next.Message.ShouldBe(Signal(webhook.Id, 3, head));
        (await DeliverAsync(next.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_3_4");
    }

    // Events in the middle of the log that expired before older ones (EventRetentionHours lowered after the older ones
    // were written): the page ends at the gap and is delivered, not taken for a replica behind, and the gap then counts as
    // expired history.
    [Fact]
    public async Task AGapInsideThePage_DeliversTheEventsBeforeIt_AndThenCountsItAsExpired()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), Annotation("rst.d"), Annotation("rst.e"));
        _log.ExpireRange(Organization, Project, View, from: 3, through: 4);

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(2);
        _endpoints.Single().FailedDeliveries.ShouldBe(0);

        var atGap = _queue.Take().ShouldHaveSingleItem();
        atGap.Delay.ShouldBe(TimeSpan.Zero, "the next page goes at once, not as a re-send behind the replica");
        atGap.Message.ShouldBe(Signal(webhook.Id, 3, head));
        (await DeliverAsync(atGap.Message)).ShouldBe(ChangeEventDeliveryOutcome.Expired);
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(4);
        var stored = _endpoints.Single();
        stored.FailedDeliveries.ShouldBe(1);
        stored.LastFailure!.Message.ShouldBe("The events 3 to 4 of the view default expired before they were delivered.");

        var after = _queue.Take().ShouldHaveSingleItem();
        (await DeliverAsync(after.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests[^1].MessageId.ShouldBe($"msg_{webhook.Id}_{View}_5_5");
        _endpoints.Single().FailedDeliveries.ShouldBe(0);
    }

    [Fact]
    public async Task ACursorAnotherWorkerWroteFirst_StopsThisOne_WhichComesBackAsASignal()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id) });
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500."));
        _cursors.ConcurrentWritesLeft = 1;

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Superseded);

        // its retry was queued before the cursor write lost, and ends stale unless the cursor waits for that attempt
        var sent = _queue.Take();
        sent.Count.ShouldBe(2);
        sent[0].ShouldBe((Signal(webhook.Id, 1, head) with { Attempt = 1 }, TimeSpan.FromSeconds(30)));
        sent[1].ShouldBe((Signal(webhook.Id, 1, head) with { Behind = 1 }, TimeSpan.FromSeconds(5)));
        _endpoints.Single().LastFailure.ShouldBeNull();
    }

    // Two first signals of a new webhook, handled in the other order (several instances, a queue that is not FIFO): the
    // later one stores the cursor at its events, and the earlier one lowers it, so neither group is lost.
    [Fact]
    public async Task TheFirstSignalsOfAWebhook_InAnyOrder_LoseNothing()
    {
        var webhook = await CreateWebhookAsync();
        var first = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"));
        var second = await AppendAsync(Annotation("rst.d"), Annotation("rst.e"));

        (await DeliverAsync(Signal(webhook.Id, 4, second))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        Cursor(webhook.Id)!.StartedAfter.ShouldBe(3);

        (await DeliverAsync(Signal(webhook.Id, 1, first))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        _sender.Requests.Select(request => request.MessageId).ShouldBe([$"msg_{webhook.Id}_{View}_4_5", $"msg_{webhook.Id}_{View}_1_3"]);
        Cursor(webhook.Id)!.StartedAfter.ShouldBe(0);
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(3, "4 and 5 go again with the next signal: at least once");
        _logger.Entries.ShouldContain(entry => entry.Message.Contains("was lowered from 5 to 0"));
    }

    // The first signal meets a replica behind and comes back later; a second signal meanwhile delivers from the cursor
    // the first one stored, so the first one's events go with it.
    [Fact]
    public async Task AFirstSignalBehindTheReplica_KeepsItsStart_ForTheSignalsAfterIt()
    {
        var webhook = await CreateWebhookAsync();
        var first = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"));
        _log.HideNewest(Organization, Project, View, 1);

        (await DeliverAsync(Signal(webhook.Id, 1, first))).ShouldBe(ChangeEventDeliveryOutcome.Behind);
        var again = _queue.Take().Single().Message;

        _log.HideNewest(Organization, Project, View, 0);
        var second = await AppendAsync(Annotation("rst.c"));
        (await DeliverAsync(Signal(webhook.Id, 3, second))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        (await DeliverAsync(again)).ShouldBe(ChangeEventDeliveryOutcome.UpToDate);

        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_3");
    }

    // Another worker stores the cursor at a later signal between this one's read and write: this one reads it again and
    // lowers it.
    [Fact]
    public async Task ACursorStartedByALaterSignalMeanwhile_IsLowered()
    {
        var webhook = await CreateWebhookAsync();
        var first = await AppendAsync(Annotation("rst.a"), Annotation("rst.b"));
        await AppendAsync(Annotation("rst.c"));
        _cursors.BeforeNextSave = () => _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 3, StartedAfter = 2 });

        (await DeliverAsync(Signal(webhook.Id, 1, first))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        _sender.Requests.Single().MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");
        Cursor(webhook.Id)!.StartedAfter.ShouldBe(0);
    }

    // A webhook enabled again (or given a new URL) after its page failed: the next signal delivers at once instead of
    // waiting for the retry of the old schedule, which then runs as a signal with its attempts counted from the start.
    [Fact]
    public async Task AWebhookEnabledAgain_StartsItsFailedPagesOver_AtOnce()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id), Attempt = 7, RetryAt = _time.GetUtcNow() + TimeSpan.FromHours(12) });
        var oldRetry = Signal(webhook.Id, 1, head) with { Attempt = 7 };

        await Webhooks().UpdateAsync(Organization, Project, webhook.Id, new WebhookUpdate { Enabled = false }, Ada, Cancellation);
        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Dropped);
        await Webhooks().UpdateAsync(Organization, Project, webhook.Id, new WebhookUpdate { Enabled = true }, Ada, Cancellation);

        // the old retry runs as a signal: it fails once, and the page's attempts count from 1
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 503, "The receiver answered 503."));
        (await DeliverAsync(oldRetry)).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);
        Cursor(webhook.Id)!.Attempt.ShouldBe(1);
        Cursor(webhook.Id)!.RetryGeneration.ShouldBe(1UL);
        _queue.Take().Single().Message.Attempt.ShouldBe(1);

        // the URL changes: the next signal delivers at once to the new receiver
        await Webhooks().UpdateAsync(Organization, Project, webhook.Id, new WebhookUpdate { Url = "https://fixed.example.org/hooks/1" }, Ada, Cancellation);
        var later = await AppendAsync(Annotation("rst.payroll"));
        (await DeliverAsync(Signal(webhook.Id, 2, later))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests[^1].Url.ShouldBe("https://fixed.example.org/hooks/1");
        _sender.Requests[^1].MessageId.ShouldBe($"msg_{webhook.Id}_{View}_1_2");
        Cursor(webhook.Id).ShouldBe(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 2, RetryGeneration = 2, ETag = Cursor(webhook.Id)!.ETag });
    }

    // The queue fails to take the retry: the cursor is not written, so the queue's own retry of the message posts again
    // instead of finding a retry that nobody sent.
    [Fact]
    public async Task ARetryTheQueueDidNotTake_LeavesTheCursor_ForTheMessageTriedAgain()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _sender.Always = new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500.");
        _queue.FailuresLeft = 1;

        await Should.ThrowAsync<InvalidOperationException>(() => DeliverAsync(Signal(webhook.Id, 1, head)));
        Cursor(webhook.Id)!.Attempt.ShouldBe(0);

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);
        Cursor(webhook.Id)!.Attempt.ShouldBe(1);
        _queue.Take().ShouldHaveSingleItem().Message.Attempt.ShouldBe(1);
    }

    // A retry whose page is over (its next-page message was lost, or the page went with a signal) hands on the head, as the
    // signals that came while it waited were left to it.
    [Fact]
    public async Task AStaleRetryOfAPageThatIsOver_HandsOnTheHead()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id), DeliveredThrough = 1 });
        var later = await AppendAsync(Annotation("rst.payroll"), Annotation("rst.hr"));

        (await DeliverAsync(Signal(webhook.Id, 1, head) with { Attempt = 2 })).ShouldBe(ChangeEventDeliveryOutcome.Stale);

        _queue.Take().ShouldHaveSingleItem().ShouldBe((Signal(webhook.Id, 2, later), TimeSpan.Zero));
        _sender.Requests.ShouldBeEmpty();

        // a stale retry while another attempt of the page waits hands on nothing: that retry does
        _cursors.Put(Cursor(webhook.Id)! with { Attempt = 3, RetryAt = _time.GetUtcNow() + TimeSpan.FromMinutes(30) });
        (await DeliverAsync(Signal(webhook.Id, 1, head) with { Attempt = 2 })).ShouldBe(ChangeEventDeliveryOutcome.Stale);
        _queue.Sent.ShouldBeEmpty();
    }

    // A receiver that does not answer in time pauses its webhook: the pages of its other views fail at once without a
    // connection (no worker waits for the timeout), keep the real failure, and after the pause they connect again.
    [Fact]
    public async Task AWebhookThatTimedOut_IsPaused_AndItsOtherPagesDoNotConnect()
    {
        const string staging = "staging";
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        var stagingHead = await AppendToAsync(staging, Annotation("rst.billing"));
        var timeout = new ChangeEventSendResult(ChangeEventSendOutcome.TimedOut, null, "The receiver did not answer within 10 seconds.");
        _sender.Results.Enqueue(timeout);

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);
        _endpoints.Single().PausedUntil.ShouldBe(_time.GetUtcNow() + ChangeEventDeliverer.PauseAfterTimeout);
        _queue.Take();

        var stagingSignal = ChangeEventDeliveryMessage.ForWebhook(Organization, Project, staging, webhook.Id, 1, stagingHead);
        (await DeliverAsync(stagingSignal)).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);

        _sender.Requests.ShouldHaveSingleItem("the paused page does not connect");
        _endpoints.Single().LastFailure!.Message.ShouldBe(timeout.Message);
        _endpoints.Single().PausedUntil.ShouldBe(_time.GetUtcNow() + ChangeEventDeliverer.PauseAfterTimeout, "a page not sent does not extend the pause");
        var stagingRetry = _queue.Take().ShouldHaveSingleItem();
        stagingRetry.Message.Attempt.ShouldBe(1);

        // after the pause the retry connects, and a delivered page ends the pause
        _time.Advance(stagingRetry.Delay);
        (await DeliverAsync(stagingRetry.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        _sender.Requests.Count.ShouldBe(2);
        _endpoints.Single().PausedUntil.ShouldBeNull();
    }

    [Fact]
    public async Task ARetryThatDelivers_ReadsTheHead_ForTheSignalsDroppedWhileItWaited()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _sender.Results.Enqueue(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 500, "The receiver answered 500."));
        await DeliverAsync(Signal(webhook.Id, 1, head));
        var retry = _queue.Take().Single();

        var later = await AppendAsync(Annotation("rst.payroll"), Annotation("rst.hr"));
        (await DeliverAsync(Signal(webhook.Id, 2, later))).ShouldBe(ChangeEventDeliveryOutcome.RetryPending);

        _time.Advance(retry.Delay);
        (await DeliverAsync(retry.Message)).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        var next = _queue.Take().ShouldHaveSingleItem();
        next.Message.ShouldBe(Signal(webhook.Id, 2, later));
        await DeliverAsync(next.Message);
        Cursor(webhook.Id)!.DeliveredThrough.ShouldBe(3);
    }

    [Fact]
    public async Task ARecoveredRetry_IsDeliveredWhenItsAttemptIsTheCursors()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _cursors.Put(new ChangeEventCursor { Key = Key(webhook.Id), Attempt = 3, RetryAt = _time.GetUtcNow() + TimeSpan.FromHours(1) });

        (await DeliverAsync(Signal(webhook.Id, 1, head) with { Attempt = 3, Recovered = true })).ShouldBe(ChangeEventDeliveryOutcome.Delivered);
        Cursor(webhook.Id)!.Attempt.ShouldBe(0);
        Cursor(webhook.Id)!.RetryAt.ShouldBeNull();
    }

    [Fact]
    public async Task ACursorAtTheHead_IsUpToDate()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        await DeliverAsync(Signal(webhook.Id, 1, head));

        (await DeliverAsync(Signal(webhook.Id, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.UpToDate);
        _sender.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task DuringTheGraceOfARotation_BothSecretsSign()
    {
        var webhook = await CreateWebhookAsync();
        var rotated = await Webhooks().RotateSecretAsync(Organization, Project, webhook.Id, Ada, Cancellation);
        var head = await AppendAsync(Annotation("rst.billing"));

        await DeliverAsync(Signal(webhook.Id, 1, head));

        var request = _sender.Requests.Single();
        WebhookSecrets.TryGetKey(rotated.Secret, out var current).ShouldBeTrue();
        WebhookSecrets.TryGetKey(webhook.Secret, out var previous).ShouldBeTrue();
        var body = request.Body.ToArray();
        request.Signature.ShouldBe($"{ExpectedSignature(current, request.MessageId, request.Timestamp, body)} {ExpectedSignature(previous, request.MessageId, request.Timestamp, body)}");

        // after the grace only the current secret signs
        _time.Advance(TimeSpan.FromHours(_options.Webhooks.SecretGraceHours) + TimeSpan.FromSeconds(1));
        await DeliverAsync(Signal(webhook.Id, 2, await AppendAsync(Annotation("rst.payroll"))));
        var after = _sender.Requests[1];
        after.Signature.ShouldBe(ExpectedSignature(current, after.MessageId, after.Timestamp, after.Body.ToArray()));
    }

    [Fact]
    public async Task EventGrid_GetsThePageWithoutTheActor_ThroughItsOwnCursor()
    {
        var webhook = await CreateWebhookAsync(new WebhookCreate { Url = Url, IncludeActor = true });
        var head = await AppendAsync(Annotation("rst.billing"), KeyValue("db.password"));

        (await DeliverAsync(ChangeEventDeliveryMessage.ForEventGrid(Organization, Project, View, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.Delivered);

        var page = _eventGrid.Pages.ShouldHaveSingleItem();
        page.Select(change => change.Sequence).ShouldBe([ChangeEventSequence.Format(1), ChangeEventSequence.Format(2)]);
        page.ShouldAllBe(change => change.Data.Actor == null);
        _cursors[ChangeEventCursorKey.EventGrid(Organization, Project, View)]!.DeliveredThrough.ShouldBe(2);
        Cursor(webhook.Id).ShouldBeNull("each sink has its own cursor");
        _sender.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task EventGrid_RetriesAFailure_AndAfterTheLastAttemptLogsAnErrorAndSkipsThePage()
    {
        _options.Webhooks.MaxAttempts = 2;
        var head = await AppendAsync(Annotation("rst.billing"));
        _eventGrid.Always = new ChangeEventSendResult(ChangeEventSendOutcome.Failed, 503, "Event Grid answered 503 (ServiceUnavailable).");

        (await DeliverAsync(ChangeEventDeliveryMessage.ForEventGrid(Organization, Project, View, 1, head))).ShouldBe(ChangeEventDeliveryOutcome.RetryScheduled);
        var retry = _queue.Take().ShouldHaveSingleItem();
        retry.Message.Attempt.ShouldBe(1);
        _time.Advance(retry.Delay);

        (await DeliverAsync(retry.Message)).ShouldBe(ChangeEventDeliveryOutcome.Failed);

        _cursors[ChangeEventCursorKey.EventGrid(Organization, Project, View)]!.DeliveredThrough.ShouldBe(1);
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && entry.Message.Contains("could not be sent to Event Grid in 2 attempts and were skipped"));
    }

    [Fact]
    public async Task EventGridWithoutASink_DropsTheMessage()
    {
        var head = await AppendAsync(Annotation("rst.billing"));
        var deliverer = new ChangeEventDeliverer(_endpoints, _cursors, _log, _queue, Webhooks(), _sender, Options.Create(_options), eventGrid: null, _time, _logger);

        (await deliverer.DeliverAsync(ChangeEventDeliveryMessage.ForEventGrid(Organization, Project, View, 1, head), Cancellation)).ShouldBe(ChangeEventDeliveryOutcome.Dropped);
        _cursors.Saves.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFailureOfThePlatform_Throws_AndCountsNothingAgainstTheWebhook()
    {
        var webhook = await CreateWebhookAsync();
        var head = await AppendAsync(Annotation("rst.billing"));
        _cursors.Failure = new InvalidOperationException("Cosmos DB is not available.");

        await Should.ThrowAsync<InvalidOperationException>(() => DeliverAsync(Signal(webhook.Id, 1, head)));

        _sender.Requests.ShouldBeEmpty();
        _queue.Sent.ShouldBeEmpty();
        _endpoints.Single().LastFailure.ShouldBeNull();
        _endpoints.Single().FailedDeliveries.ShouldBe(0);
    }

    private static string ExpectedSignature(byte[] key, string messageId, long timestamp, byte[] body)
    {
        var content = Encoding.UTF8.GetBytes($"{messageId}.{timestamp}.").Concat(body).ToArray();
        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, content));
    }

    private static ChangeEventDeliveryMessage Signal(string webhookId, long from, long through)
    {
        return ChangeEventDeliveryMessage.ForWebhook(Organization, Project, View, webhookId, from, through);
    }

    private static ChangeEventCursorKey Key(string webhookId) => ChangeEventCursorKey.Webhook(Organization, Project, webhookId, View);

    private static ChangeEntry Annotation(string key) => ChangeEntry.ForAnnotation(key, ChangeOperations.Updated);

    private static ChangeEntry KeyValue(string key) => ChangeEntry.ForKeyValue(key, ChangeOperations.Updated, 2, KeyValueProtection.Standard);

    // The event as the watch reads it from the log.
    private async Task<ChangeCloudEvent> WatchedAsync(long sequence)
    {
        var page = await _log.ReadAsync(Organization, Project, View, sequence - 1, 1, cancellationToken: Cancellation);
        return page.Events.Single();
    }

    private ChangeEventCursor? Cursor(string webhookId) => _cursors[Key(webhookId)];

    // One record per entry, each with the actor; the head after the append.
    private Task<long> AppendAsync(params ChangeEntry[] entries) => AppendToAsync(View, entries);

    private async Task<long> AppendToAsync(string view, params ChangeEntry[] entries)
    {
        var records = entries
            .Select(entry => new ChangeRecord
            {
                Id = ChangeRecordIds.New(_time.GetUtcNow()),
                Organization = Organization,
                PartitionKey = $"{Project}.rst.billing",
                Project = Project,
                View = view,
                Time = _time.GetUtcNow(),
                Actor = Actor,
                Changes = [entry],
            })
            .ToList();
        var result = await _log.AppendAsync(Organization, Project, view, records, Cancellation);
        return result.Head;
    }

    private Task<WebhookWithSecret> CreateWebhookAsync(WebhookCreate? create = null)
    {
        return Webhooks().CreateAsync(Organization, Project, create ?? new WebhookCreate { Url = Url }, Ada, Cancellation);
    }

    private WebhookService Webhooks()
    {
        return new WebhookService(_endpoints, _cursors, _protector, _policies, Options.Create(_options), _policies, _time);
    }

    private Task<ChangeEventDeliveryOutcome> DeliverAsync(ChangeEventDeliveryMessage message)
    {
        return new ChangeEventDeliverer(_endpoints, _cursors, _log, _queue, Webhooks(), _sender, Options.Create(_options), _eventGrid, _time, _logger)
            .DeliverAsync(message, Cancellation);
    }

    // Runs the messages sent until none is left, as the queue would.
    private async Task DrainAsync()
    {
        for (var round = 0; round < 20 && _queue.Sent.Count > 0; round++)
        {
            foreach (var (message, delay) in _queue.Take())
            {
                _time.Advance(delay);
                await DeliverAsync(message);
            }
        }

        _queue.Sent.ShouldBeEmpty();
    }
}
