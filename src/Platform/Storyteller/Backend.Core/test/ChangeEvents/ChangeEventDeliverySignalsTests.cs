using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The signals after an append (spec 424-49, section 6): one per enabled webhook of the project that takes the view, with
// or without a type of the group (its delivery moves its cursor over the others), read from the store each time, and one
// for Event Grid when the deployment has a topic; each names the group's first sequence and the head, and none is sent for
// a group without events. AddChangeEventDeliveries puts them in place of the no-op signals.
public class ChangeEventDeliverySignalsTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string View = "default";
    private const string Url = "https://hooks.example.com/services/T000/B000/secret-token";

    private static readonly AuditActor Ada = AuditActor.Account("user-ada", "Ada");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeWebhookEndpointStore _endpoints = new();
    private readonly FakeChangeEventDeliveryQueue _queue = new();
    private readonly FakeChangeEventLog _log = new();
    private readonly ChangeEventsOptions _options = new() { Enabled = true };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OneSignalPerEnabledWebhook_ThatTakesTheView_WhateverItsTypes()
    {
        var all = await CreateAsync(new WebhookCreate { Url = Url });
        var thisView = await CreateAsync(new WebhookCreate { Url = Url, Views = [View, "staging"] });
        var keyValues = await CreateAsync(new WebhookCreate { Url = Url, Types = ["keyvalue"] });
        var updates = await CreateAsync(new WebhookCreate { Url = Url, Types = ["annotation.updated"] });

        // none of the group's types: signalled all the same, so its cursor follows the head
        var configurations = await CreateAsync(new WebhookCreate { Url = Url, Types = ["configuration"] });
        var deletes = await CreateAsync(new WebhookCreate { Url = Url, Types = ["annotation.deleted"] });
        await CreateAsync(new WebhookCreate { Url = Url, Views = ["staging"] });
        await CreateAsync(new WebhookCreate { Url = Url, Enabled = false });
        await AppendAsync(View, ChangeEntry.ForAnnotation("rst.old", ChangeOperations.Created));

        var group = await AppendAsync(
            View,
            ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated),
            ChangeEntry.ForKeyValue("db.password", ChangeOperations.Created, 1, KeyValueProtection.Standard));
        await Signals().SignalAsync(group, Cancellation);

        _queue.Sent.Select(sent => sent.Message.WebhookId).ShouldBe([all.Id, thisView.Id, keyValues.Id, updates.Id, configurations.Id, deletes.Id], ignoreOrder: true);
        _queue.Sent.ShouldAllBe(sent => sent.Delay == TimeSpan.Zero);
        _queue.Sent.ShouldAllBe(sent => sent.Message == ChangeEventDeliveryMessage.ForWebhook(Organization, Project, View, sent.Message.WebhookId!, 2, 3));
        _endpoints.Calls.Last().ShouldBe("list", "the webhooks are read from the store, one query per group");
        _endpoints.Calls.Count(call => call == "list").ShouldBe(1);
    }

    [Fact]
    public async Task AWebhookChangedAfterTheLastSignal_IsSeenAtOnce()
    {
        var webhook = await CreateAsync(new WebhookCreate { Url = Url });
        var signals = Signals();
        await signals.SignalAsync(await AppendAsync(View, ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated)), Cancellation);
        _queue.Take().ShouldHaveSingleItem();

        await Webhooks().UpdateAsync(Organization, Project, webhook.Id, new WebhookUpdate { Enabled = false }, Ada, Cancellation);
        await signals.SignalAsync(await AppendAsync(View, ChangeEntry.ForAnnotation("rst.payroll", ChangeOperations.Updated)), Cancellation);

        _queue.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithATopic_EventGridIsSignalledToo()
    {
        _options.EventGrid.Endpoint = "https://topic.westeurope-1.eventgrid.azure.net/api/events";
        var group = await AppendAsync(View, ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated));

        await Signals().SignalAsync(group, Cancellation);

        var sent = _queue.Sent.ShouldHaveSingleItem();
        sent.Message.ShouldBe(ChangeEventDeliveryMessage.ForEventGrid(Organization, Project, View, 1, 1));
    }

    [Fact]
    public async Task AGroupWithoutEvents_SignalsNothing()
    {
        _options.EventGrid.Endpoint = "https://topic.westeurope-1.eventgrid.azure.net/api/events";
        await CreateAsync(new WebhookCreate { Url = Url });
        var group = new ChangeEventAppendedGroup(Organization, Project, View, [], new ChangeEventAppendResult { Ranges = [], Head = 4, AppendedRecords = 0 });

        await Signals().SignalAsync(group, Cancellation);

        _queue.Sent.ShouldBeEmpty();
        _endpoints.Calls.ShouldNotContain("list");
    }

    [Fact]
    public async Task AGroupProcessedAgain_SignalsAgain()
    {
        var webhook = await CreateAsync(new WebhookCreate { Url = Url });
        var record = Record(View, ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated));
        var processor = new ChangeRecordProcessor(_log, new FakeChangeRecordParking(), Signals(), timeProvider: _time);

        await processor.ProcessAsync([record], Cancellation);
        await processor.ProcessAsync([record], Cancellation);

        _queue.Sent.Select(sent => sent.Message).ShouldBe(
        [
            ChangeEventDeliveryMessage.ForWebhook(Organization, Project, View, webhook.Id, 1, 1),
            ChangeEventDeliveryMessage.ForWebhook(Organization, Project, View, webhook.Id, 1, 1),
        ]);
    }

    [Fact]
    public async Task AFailureToSend_FailsTheGroup_SoItIsTriedAgain()
    {
        await CreateAsync(new WebhookCreate { Url = Url });
        _queue.FailuresLeft = 1;
        var group = await AppendAsync(View, ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated));

        await Should.ThrowAsync<InvalidOperationException>(() => Signals().SignalAsync(group, Cancellation));
    }

    [Fact]
    public void AddChangeEventDeliveries_PutsTheSignalsInPlaceOfTheNoOp_InEitherOrder()
    {
        foreach (var deliveriesFirst in new[] { false, true })
        {
            var services = new ServiceCollection();
            var policies = new FakeKeyValuePolicies();
            services.AddLogging();
            services.AddSingleton<IChangeEventLog>(_log);
            services.AddSingleton<IChangeRecordParking>(new FakeChangeRecordParking());
            services.AddSingleton<IChangeRecordReader>(new FakeChangeRecordReader());
            services.AddSingleton<IWebhookEndpointStore>(_endpoints);
            services.AddSingleton<IChangeEventCursorStore>(new FakeChangeEventCursorStore());
            services.AddSingleton<IChangeEventDeliveryQueue>(_queue);
            services.AddSingleton<IWebhookSender>(new FakeWebhookSender());
            services.AddSingleton<IValueProtector>(new FakeValueProtector());
            services.AddSingleton<IKeyValuePolicyStore>(policies);

            if (deliveriesFirst)
            {
                services.AddChangeEventDeliveries();
                services.AddChangeEvents(new ConfigurationBuilder().Build());
            }
            else
            {
                services.AddChangeEvents(new ConfigurationBuilder().Build());
                services.AddChangeEventDeliveries();
            }

            using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            provider.GetRequiredService<IChangeEventSignals>().ShouldBeOfType<ChangeEventDeliverySignals>();
            provider.GetServices<IChangeEventSignals>().ShouldHaveSingleItem();
            provider.GetRequiredService<ChangeEventDeliverer>().ShouldNotBeNull();
        }
    }

    private static ChangeRecord Record(string view, params ChangeEntry[] entries)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(DateTimeOffset.UtcNow),
            Organization = Organization,
            PartitionKey = $"{Project}.rst.billing",
            Project = Project,
            View = view,
            Time = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
            Changes = entries,
        };
    }

    private async Task<ChangeEventAppendedGroup> AppendAsync(string view, params ChangeEntry[] entries)
    {
        var records = new[] { Record(view, entries) };
        var append = await _log.AppendAsync(Organization, Project, view, records, Cancellation);
        return new ChangeEventAppendedGroup(Organization, Project, view, records, append);
    }

    private Task<WebhookWithSecret> CreateAsync(WebhookCreate create)
    {
        return Webhooks().CreateAsync(Organization, Project, create, Ada, Cancellation);
    }

    private WebhookService Webhooks()
    {
        var policies = new FakeKeyValuePolicies();
        return new WebhookService(_endpoints, new FakeChangeEventCursorStore(), new FakeValueProtector(), policies, Options.Create(_options), policies, _time);
    }

    private ChangeEventDeliverySignals Signals()
    {
        return new ChangeEventDeliverySignals(_endpoints, _queue, Options.Create(_options));
    }
}
