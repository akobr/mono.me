#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using _42.Platform.Storyteller.KeyValues.Protection;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The webhooks of a project and the cursors of their deliveries in the container events (spec 424-49, sections 8.1 and
// 8.4): a webhook in its project's partition with its URL and secret protected, writes guarded by the ETag of their read,
// the delete that takes the webhook's cursors (and no other), the cursors of some views only, the delivery state of a
// webhook and of a cursor read back as written, a webhook cursor that is never written without its webhook,
// the Event Grid cursor in the partition of the view's log, which the log reads past, isolation by organization, and 501
// without the container. Every test has its own project.
public class WebhookStoreTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Organization = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string Url = "https://hooks.example.com/services/T000/secret-token?code=abc";

    private static readonly AuditActor Ada = AuditActor.Account("user_webhooks", "Ada");

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private IWebhookEndpointStore Endpoints => Context.Services.GetRequiredService<IWebhookEndpointStore>();

    private IChangeEventCursorStore Cursors => Context.Services.GetRequiredService<IChangeEventCursorStore>();

    [Fact]
    public async Task AWebhook_IsStoredInItsProjectsPartition_WithItsUrlAndSecretProtected()
    {
        var project = NewProject("stored");
        var service = Context.Services.GetRequiredService<WebhookService>();

        var created = await service.CreateAsync(
            Organization,
            project,
            new WebhookCreate { Url = Url, Description = "Slack", Views = [View], Types = ["annotation", "configuration.changed"], IncludeActor = true },
            Ada);

        var repository = Repositories.GetEventsContainer(Organization);
        using var response = await repository.Container.ReadItemStreamAsync($"whk.{created.Id}", repository.Key(PartitionKeys.GetWebhooks(project)));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = ChangeEventJson.Load(response.Content);
        var text = raw.ToString();

        raw.Value<string>("RecordKind").Should().Be("webhook");
        raw.Value<string>("Organization").Should().Be(Organization);
        raw.Value<string>("PartitionKey").Should().Be($"{project}.webhooks");
        raw.Value<string>("UrlHost").Should().Be("hooks.example.com");
        raw["Url"]!.Value<string>("Protection").Should().Be("Standard");
        raw["Url"]!["Encrypted"].Should().NotBeNull();
        raw["Secret"]!["Encrypted"].Should().NotBeNull();
        text.Should().NotContain("secret-token").And.NotContain("code=abc").And.NotContain(created.Secret).And.NotContain(created.Secret[WebhookSecrets.Prefix.Length..]);

        var endpoint = (await Endpoints.GetAsync(Organization, project, created.Id)).Should().NotBeNull().And.Subject.As<WebhookEndpoint>();
        endpoint.ETag.Should().NotBeNullOrEmpty();
        endpoint.Description.Should().Be("Slack");
        endpoint.Views.Should().Equal(View);
        endpoint.Types.Should().Equal("annotation", "configuration.changed");
        endpoint.IncludeActor.Should().BeTrue();
        endpoint.Enabled.Should().BeTrue();
        endpoint.Created.Should().Be(created.Created);
        endpoint.Protection.Should().Be(KeyValueProtection.Standard);

        // the deliveries read them back with the deployment's protector
        (await service.GetUrlAsync(endpoint)).Should().Be(Url);
        WebhookSecrets.TryGetKey(created.Secret, out var key).Should().BeTrue();
        (await service.GetSigningKeysAsync(endpoint)).Should().ContainSingle().Which.Should().Equal(key);

        (await Endpoints.ListAsync(Organization, project)).Select(listed => listed.Id).Should().Equal(created.Id);
        (await Endpoints.CountAsync(Organization, project)).Should().Be(1);
    }

    [Fact]
    public async Task Replace_NeedsTheETagOfTheRead()
    {
        var project = NewProject("replace");
        var first = await Endpoints.CreateAsync(NewEndpoint(project));

        var replaced = await Endpoints.TryReplaceAsync(first with { Description = "second" });
        var stale = await Endpoints.TryReplaceAsync(first with { Description = "stale" });

        replaced.Should().NotBeNull();
        replaced!.ETag.Should().NotBe(first.ETag);
        stale.Should().BeNull();
        (await Endpoints.GetAsync(Organization, project, first.Id))!.Description.Should().Be("second");

        (await Endpoints.DeleteAsync(Organization, project, first.Id)).Should().BeTrue();
        (await Endpoints.TryReplaceAsync(replaced with { Description = "after the delete" })).Should().BeNull();
        (await Endpoints.GetAsync(Organization, project, first.Id)).Should().BeNull();
    }

    [Fact]
    public async Task List_TakesTheWebhooksOfTheProjectOnly_TheOldestFirst_AndNoCursor()
    {
        var project = NewProject("list");
        var now = DateTimeOffset.UtcNow;
        var later = await Endpoints.CreateAsync(NewEndpoint(project, now.AddMinutes(1)));
        var earlier = await Endpoints.CreateAsync(NewEndpoint(project, now));
        await Endpoints.CreateAsync(NewEndpoint(NewProject("other")));
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = ChangeEventCursorKey.Webhook(Organization, project, earlier.Id, View), DeliveredThrough = 3 })).Should().NotBeNull();

        (await Endpoints.ListAsync(Organization, project)).Select(endpoint => endpoint.Id).Should().Equal(earlier.Id, later.Id);
        (await Endpoints.CountAsync(Organization, project)).Should().Be(2);
        (await Endpoints.ListAsync(Organization, NewProject("empty"))).Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_TakesTheCursorsOfTheWebhook_AndNoOther()
    {
        var project = NewProject("delete");
        var deleted = await Endpoints.CreateAsync(NewEndpoint(project));
        var kept = await Endpoints.CreateAsync(NewEndpoint(project));
        var cursors = new[]
        {
            ChangeEventCursorKey.Webhook(Organization, project, deleted.Id, View),
            ChangeEventCursorKey.Webhook(Organization, project, deleted.Id, "staging"),
            ChangeEventCursorKey.Webhook(Organization, project, kept.Id, View),
            ChangeEventCursorKey.EventGrid(Organization, project, View),
        };

        foreach (var key in cursors)
        {
            (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 1 })).Should().NotBeNull(key.ToString());
        }

        (await Endpoints.DeleteAsync(Organization, project, deleted.Id)).Should().BeTrue();

        (await Endpoints.GetAsync(Organization, project, deleted.Id)).Should().BeNull();
        (await Cursors.GetAsync(cursors[0])).Should().BeNull();
        (await Cursors.GetAsync(cursors[1])).Should().BeNull();
        (await Cursors.GetAsync(cursors[2])).Should().NotBeNull();
        (await Cursors.GetAsync(cursors[3])).Should().NotBeNull();
        (await Endpoints.GetAsync(Organization, project, kept.Id)).Should().NotBeNull();
        (await Endpoints.DeleteAsync(Organization, project, deleted.Id)).Should().BeFalse();

        await Cursors.DeleteWebhookCursorsAsync(Organization, project, kept.Id);
        (await Cursors.GetAsync(cursors[2])).Should().BeNull();
        (await Endpoints.GetAsync(Organization, project, kept.Id)).Should().NotBeNull("the cursors go, the webhook stays");
    }

    // An update of a webhook's views deletes the cursors of the views it left out, and only those.
    [Fact]
    public async Task TheCursorsOfSomeViews_AreDeleted_AndTheOthersKept()
    {
        var project = NewProject("views");
        var webhook = await Endpoints.CreateAsync(NewEndpoint(project));
        var other = await Endpoints.CreateAsync(NewEndpoint(project));
        var keys = new[] { View, "staging", "qa" }.Select(view => ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, view)).ToList();
        var otherKey = ChangeEventCursorKey.Webhook(Organization, project, other.Id, "staging");

        foreach (var key in keys.Append(otherKey))
        {
            (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 2 })).Should().NotBeNull(key.ToString());
        }

        await Cursors.DeleteWebhookCursorsAsync(Organization, project, webhook.Id, view => view != View);

        (await Cursors.GetAsync(keys[0])).Should().NotBeNull();
        (await Cursors.GetAsync(keys[1])).Should().BeNull();
        (await Cursors.GetAsync(keys[2])).Should().BeNull();
        (await Cursors.GetAsync(otherKey)).Should().NotBeNull("another webhook's");
    }

    // What the deliveries keep on a webhook (the generation, the pause after a timeout) is read back as written.
    [Fact]
    public async Task TheDeliveryStateOfAWebhook_IsReadBackAsWritten()
    {
        var project = NewProject("state");
        var created = await Endpoints.CreateAsync(NewEndpoint(project));
        var pausedUntil = new DateTimeOffset(2026, 12, 6, 12, 0, 20, TimeSpan.Zero);

        var replaced = await Endpoints.TryReplaceAsync(created with
        {
            Generation = 3,
            PausedUntil = pausedUntil,
            FailedDeliveries = 2,
            LastFailure = new WebhookFailure { At = pausedUntil.AddSeconds(-20), Message = "The receiver did not answer within 10 seconds." },
        });

        replaced.Should().NotBeNull();
        var read = (await Endpoints.GetAsync(Organization, project, created.Id))!;
        read.Generation.Should().Be(3);
        read.PausedUntil.Should().Be(pausedUntil);
        read.FailedDeliveries.Should().Be(2);
        read.LastFailure!.Message.Should().Be("The receiver did not answer within 10 seconds.");
    }

    [Fact]
    public async Task ACursor_IsCreatedOnce_AndMovedOnlyWithTheETagOfItsRead()
    {
        var project = NewProject("cursor");
        var webhook = await Endpoints.CreateAsync(NewEndpoint(project));
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        var retryAt = new DateTimeOffset(2026, 12, 6, 12, 30, 0, TimeSpan.Zero);

        (await Cursors.GetAsync(key)).Should().BeNull();

        var created = await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 5 });
        created.Should().NotBeNull();
        created!.ETag.Should().NotBeNullOrEmpty();
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 6 })).Should().BeNull("another worker created it first");

        var moved = await Cursors.TrySaveAsync(created with { DeliveredThrough = 9, StartedAfter = 4, Attempt = 2, RetryAt = retryAt, RetryGeneration = 3 });
        moved.Should().NotBeNull();
        (await Cursors.TrySaveAsync(created with { DeliveredThrough = 12 })).Should().BeNull("another worker moved it first");

        var read = await Cursors.GetAsync(key);
        read.Should().NotBeNull();
        read!.Key.Should().Be(key);
        read.DeliveredThrough.Should().Be(9);
        read.StartedAfter.Should().Be(4);
        read.Attempt.Should().Be(2);
        read.RetryAt.Should().Be(retryAt);
        read.RetryGeneration.Should().Be(3UL);
        read.ETag.Should().Be(moved!.ETag);

        var repository = Repositories.GetEventsContainer(Organization);
        using var response = await repository.Container.ReadItemStreamAsync($"whc.{webhook.Id}.{View}", repository.Key(PartitionKeys.GetWebhooks(project)));
        var raw = ChangeEventJson.Load(response.Content);
        raw.Value<string>("RecordKind").Should().Be("event-cursor");
        raw.Value<string>("Sink").Should().Be("Webhook");
        raw.Value<string>("WebhookId").Should().Be(webhook.Id);
    }

    // The batch of a webhook cursor reads its webhook: once the webhook is gone, no cursor of it is written again.
    [Fact]
    public async Task AWebhookCursor_IsNeverWrittenWithoutItsWebhook()
    {
        var project = NewProject("orphan");
        var missing = ChangeEventCursorKey.Webhook(Organization, project, Guid.NewGuid().ToString("N"), View);

        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = missing, DeliveredThrough = 1 })).Should().BeNull();
        (await Cursors.GetAsync(missing)).Should().BeNull();

        var webhook = await Endpoints.CreateAsync(NewEndpoint(project));
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        var cursor = await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 1 });
        cursor.Should().NotBeNull();

        (await Endpoints.DeleteAsync(Organization, project, webhook.Id)).Should().BeTrue();

        (await Cursors.TrySaveAsync(cursor! with { DeliveredThrough = 2 })).Should().BeNull();
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 2 })).Should().BeNull();
        (await Cursors.GetAsync(key)).Should().BeNull();
    }

    // The Event Grid cursor of a view lives in the partition of the view's log, whose reads take segments only.
    [Fact]
    public async Task TheEventGridCursor_LivesInThePartitionOfTheLog_WhichReadsPastIt()
    {
        var project = NewProject("grid");
        var key = ChangeEventCursorKey.EventGrid(Organization, project, View);

        var cursor = await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 0 });
        cursor.Should().NotBeNull();

        var repository = Repositories.GetEventsContainer(Organization);
        using (var response = await repository.Container.ReadItemStreamAsync("egc", repository.Key(PartitionKeys.GetEvents(project, View))))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            ChangeEventJson.Load(response.Content).Value<string>("Sink").Should().Be("EventGrid");
        }

        var log = new CosmosChangeEventLog(Repositories, Options.Create(new ChangeEventsOptions { Enabled = true }));
        var append = await log.AppendAsync(Organization, project, View, [Record(project, 3)]);
        var page = await log.ReadAsync(Organization, project, View, after: 0, limit: 100);

        append.Head.Should().Be(3);
        page.IsExpired.Should().BeFalse();
        page.Events.Select(change => long.Parse(change.Sequence!)).Should().Equal(1, 2, 3);
        (await Cursors.TrySaveAsync(cursor! with { DeliveredThrough = 3 })).Should().NotBeNull();
        (await Cursors.GetAsync(key))!.DeliveredThrough.Should().Be(3);
    }

    [Fact]
    public async Task WebhooksAndCursors_AreIsolatedByOrganization()
    {
        var project = NewProject("tenant");
        var webhook = await Endpoints.CreateAsync(NewEndpoint(project));
        var key = ChangeEventCursorKey.Webhook(Organization, project, webhook.Id, View);
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = key, DeliveredThrough = 4 })).Should().NotBeNull();
        const string other = "other-organization";

        (await Endpoints.GetAsync(other, project, webhook.Id)).Should().BeNull();
        (await Endpoints.ListAsync(other, project)).Should().BeEmpty();
        (await Endpoints.CountAsync(other, project)).Should().Be(0);
        (await Endpoints.DeleteAsync(other, project, webhook.Id)).Should().BeFalse();
        (await Cursors.GetAsync(ChangeEventCursorKey.Webhook(other, project, webhook.Id, View))).Should().BeNull();
        (await Cursors.TrySaveAsync(new ChangeEventCursor { Key = ChangeEventCursorKey.Webhook(other, project, webhook.Id, View), DeliveredThrough = 9 }))
            .Should().BeNull("the other organization has no such webhook");
        (await Endpoints.GetAsync(Organization, project, webhook.Id)).Should().NotBeNull();
        (await Cursors.GetAsync(key))!.DeliveredThrough.Should().Be(4);
    }

    [Fact]
    public async Task AMissingContainer_IsNotConfigured()
    {
        var repositories = new WithoutEventsContainer(Repositories);
        var endpoints = new CosmosWebhookEndpointStore(repositories);
        var cursors = new CosmosChangeEventCursorStore(repositories);
        var project = NewProject("missing");
        var endpoint = NewEndpoint(project);
        var key = ChangeEventCursorKey.Webhook(Organization, project, endpoint.Id, View);

        foreach (var call in new Func<Task>[]
                 {
                     () => endpoints.ListAsync(Organization, project),
                     () => endpoints.CountAsync(Organization, project),
                     () => endpoints.GetAsync(Organization, project, endpoint.Id),
                     () => endpoints.CreateAsync(endpoint),
                     () => endpoints.TryReplaceAsync(endpoint with { ETag = "\"1\"" }),
                     () => endpoints.DeleteAsync(Organization, project, endpoint.Id),
                     () => cursors.GetAsync(key),
                     () => cursors.TrySaveAsync(new ChangeEventCursor { Key = key }),
                     () => cursors.TrySaveAsync(new ChangeEventCursor { Key = ChangeEventCursorKey.EventGrid(Organization, project, View) }),
                     () => cursors.DeleteWebhookCursorsAsync(Organization, project, endpoint.Id),
                 })
        {
            var exception = (await call.Should().ThrowAsync<FeatureNotConfiguredException>()).Which;
            exception.ErrorCode.Should().Be(ErrorCodes.ChangeEventsNotConfigured);
            exception.Message.Should().Contain("DbCreator");
        }
    }

    private static string NewProject(string name) => $"whk-{name}-{Guid.NewGuid().ToString("N")[..8]}";

    // A webhook as the service stores it, with stand-ins for the protected values.
    private static WebhookEndpoint NewEndpoint(string project, DateTimeOffset? created = null)
    {
        var stamp = AuditStamp.Of(Ada, created ?? DateTimeOffset.UtcNow);
        return new WebhookEndpoint
        {
            Organization = Organization,
            Project = project,
            Id = Guid.NewGuid().ToString("N"),
            Url = Protected(KeyValueProtection.Standard),
            UrlHost = "hooks.example.com",
            UrlFingerprint = WebhookRules.GetFingerprint(Url),
            Endpoint = WebhookRules.GetEndpoint(Url),
            Secret = Protected(KeyValueProtection.Standard),
            Protection = KeyValueProtection.Standard,
            Created = stamp,
            Modified = stamp,
        };
    }

    private static StoredValue Protected(KeyValueProtection protection)
    {
        return new StoredValue
        {
            Protection = protection,
            Length = 10,
            Encrypted = new EncryptedValue
            {
                KeyId = "https://fake.vault.local/keys/kek/1",
                Algorithm = "RSA-OAEP-256",
                WrappedKey = "d3JhcHBlZA",
                Nonce = "bm9uY2U",
                Ciphertext = "Y2lwaGVydGV4dA",
            },
        };
    }

    private static ChangeRecord Record(string project, int count)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(DateTimeOffset.UtcNow),
            Organization = Organization,
            Project = project,
            View = View,
            Time = DateTimeOffset.UtcNow,
            Changes = [.. Enumerable.Range(0, count).Select(index => ChangeEntry.ForAnnotation($"rst.webhooks{index}", ChangeOperations.Updated, ChangeCause.Direct))],
        };
    }

    // The shared provider, with an events container that does not exist.
    private sealed class WithoutEventsContainer(IContainerRepositoryProvider inner) : IContainerRepositoryProvider
    {
        public IContainerRepository GetCore() => inner.GetCore();

        public OrganizationContainer GetOrganizationContainer(string organizationName) => inner.GetOrganizationContainer(organizationName);

        public OrganizationContainer GetEventsContainer(string organizationName)
        {
            return new OrganizationContainer(organizationName, inner.GetCore().Container.Database.GetContainer("events-that-do-not-exist"));
        }
    }
}
