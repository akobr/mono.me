using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.ChangeEvents;

using Azure.Core.Pipeline;
using Azure.Messaging.EventGrid;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Event Grid (spec 424-49, section 9) on the wire: each change event reaches the topic as a CloudEvent with the watch's id,
// source, type, subject, time, sequence and data, without the actor; the same event is the same JSON on the watch, in a
// webhook's body and at Event Grid; a failure of the topic is a result for the retries; the key reaches the topic as its
// header; and the sink is registered only with a topic.
public class EventGridChangeEventSinkTests
{
    private const string Topic = "https://topic.westeurope-1.eventgrid.azure.net/api/events";

    private static readonly ChangeCloudEvent Change = new()
    {
        Id = "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b-1",
        Source = "/organizations/northwind/projects/crm/views/default",
        Type = "net.42for.storyteller.keyvalue.changed",
        Subject = "db.password",
        Time = new DateTimeOffset(2026, 12, 6, 10, 0, 0, 123, TimeSpan.Zero),
        Sequence = ChangeEventSequence.Format(42),
        Data = new ChangeEventData
        {
            Operation = ChangeOperations.Reprotected,
            Cause = ChangeCause.Direct,
            Version = 3,
            Protection = KeyValueProtection.Standard,
            Actor = new ChangeEventActor { Kind = AuditActorKind.Account, Id = "user-ada", Via = "mcp", ViaClient = "claude-desktop" },
        },
    };

    private readonly RecordingHandler _handler = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEvent_ReachesTheTopicAsTheWatchShowsIt_WithoutTheActor()
    {
        var result = await Sink().SendAsync([Change], Cancellation);

        result.ShouldBe(ChangeEventSendResult.Delivered(200));
        var request = _handler.Requests.ShouldHaveSingleItem();
        request.ContentType.ShouldStartWith("application/cloudevents-batch+json");
        var sent = JsonNode.Parse(request.Body)!.AsArray().ShouldHaveSingleItem()!.AsObject();
        var watched = JsonSerializer.SerializeToNode(Change, FunctionTestDoubles.ApiJsonSerializerOptions)!.AsObject();

        foreach (var attribute in new[] { "specversion", "id", "source", "type", "subject", "datacontenttype", "sequence" })
        {
            ((string)sent[attribute]!).ShouldBe((string)watched[attribute]!, attribute);
        }

        DateTimeOffset.Parse((string)sent["time"]!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(Change.Time);
        watched["data"]!.AsObject().Remove("Actor");
        JsonNode.DeepEquals(sent["data"], watched["data"]).ShouldBeTrue($"{sent["data"]} != {watched["data"]}");
        request.Body.ShouldNotContain("user-ada");
        request.Body.ShouldNotContain("data_base64");
    }

    [Fact]
    public async Task OneEvent_IsTheSameJsonOnTheWatchInAWebhookAndAtEventGrid()
    {
        var withoutActor = Change with { Data = Change.Data with { Actor = null } };
        var watched = JsonSerializer.SerializeToNode(withoutActor, FunctionTestDoubles.ApiJsonSerializerOptions)!;
        var webhook = JsonNode.Parse(ChangeEventDeliveryJson.SerializeBatch([withoutActor]))!.AsArray().Single()!;

        JsonNode.DeepEquals(webhook, watched).ShouldBeTrue($"{webhook} != {watched}");

        await Sink().SendAsync([Change], Cancellation);
        var sent = JsonNode.Parse(_handler.Requests.Single().Body)!.AsArray().Single()!.AsObject();
        sent["time"] = (string)watched["time"]!;
        JsonNode.DeepEquals(sent, watched).ShouldBeTrue($"{sent} != {watched}");
    }

    [Fact]
    public async Task AnAnswerThatIsNotASuccess_IsAFailureForTheRetries()
    {
        _handler.Status = HttpStatusCode.ServiceUnavailable;

        var result = await Sink().SendAsync([Change], Cancellation);

        result.Outcome.ShouldBe(ChangeEventSendOutcome.Failed);
        result.Status.ShouldBe(503);
        result.Message.ShouldStartWith("Event Grid answered 503");
    }

    [Fact]
    public async Task ATopicThatCannotBeReached_IsAFailureForTheRetries()
    {
        _handler.Failure = new HttpRequestException("No such host is known.");

        var result = await Sink().SendAsync([Change], Cancellation);

        result.ShouldBe(new ChangeEventSendResult(ChangeEventSendOutcome.Failed, null, "Event Grid could not be reached."));
    }

    [Fact]
    public async Task TheKey_ReachesTheTopicAsItsHeader()
    {
        await Sink().SendAsync([Change], Cancellation);

        _handler.Requests.Single().Key.ShouldBe("the-topic-key");
        _handler.Requests.Single().Url.GetLeftPart(UriPartial.Path).ShouldBe(Topic);
    }

    [Fact]
    public void TheSink_IsRegisteredOnlyWithATopic()
    {
        ServiceProvider Provider(string? endpoint)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ChangeEvents:EventGrid:Endpoint"] = endpoint, ["ChangeEvents:EventGrid:Key"] = "key" })
                .Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(FunctionTestDoubles.ApiJsonOptions);
            services.AddChangeEvents(configuration);
            services.AddChangeEventDeliveryChannels(configuration);
            return services.BuildServiceProvider();
        }

        using var without = Provider(null);
        without.GetService<IChangeEventGridSink>().ShouldBeNull();

        using var with = Provider(Topic);
        with.GetRequiredService<IChangeEventGridSink>().ShouldBeOfType<EventGridChangeEventSink>();
    }

    private EventGridChangeEventSink Sink()
    {
        var options = new EventGridPublisherClientOptions { Transport = new HttpClientTransport(new HttpClient(_handler)) };
        options.Retry.MaxRetries = 0;
        var client = EventGridChangeEventSink.CreateClient(new ChangeEventGridOptions { Endpoint = Topic, Key = "the-topic-key" }, null, options);
        return new EventGridChangeEventSink(client, FunctionTestDoubles.ApiJsonSerializerOptions, NullLogger<EventGridChangeEventSink>.Instance);
    }

    // The topic: keeps every request and answers with Status, or fails on the way with Failure.
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public ConcurrentQueue<(Uri Url, string? Key, string ContentType, string Body)> Requests { get; } = new();

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public Exception? Failure { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue((
                request.RequestUri!,
                request.Headers.TryGetValues("aeg-sas-key", out var keys) ? keys.Single() : null,
                request.Content.Headers.ContentType!.ToString(),
                body));

            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(Status == HttpStatusCode.OK ? string.Empty : """{"error":{"code":"ServiceUnavailable","message":"Try again."}}""", Encoding.UTF8, "application/json"),
            };
        }
    }
}
