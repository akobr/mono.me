using System.Diagnostics;
using System.Net;
using System.Text;

using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.ApplicationInsights.DependencyCollector;
using Microsoft.ApplicationInsights.WorkerService;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The HTTP client of the webhooks against a local server (spec 424-49, section 8.5): one HTTP/1.1 POST with the headers
// of Standard Webhooks, the user agent, the batch content type and the exact body, and no other header (no trace
// context); 2xx delivered, 410 gone, any other answer failed, no redirect followed, no answer within the timeout timed
// out, too many answer headers failed, a host without a public address or a URL against the rules of now refused before
// any connection; and no message names the URL.
public sealed class HttpWebhookSenderTests : IDisposable
{
    private const string Body = """[{"specversion":"1.0","id":"0193a1b2c3d47e8f9a0b1c2d3e4f5a6b-0"}]""";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly List<ServiceProvider> _providers = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APage_IsPostedOnceOverHttp11_WithTheHeadersOfStandardWebhooks_AndItsExactBody()
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Answer(204, "No Content"));

        var result = await Sender().SendAsync(Request(server, "/hooks/T000/secret-token?code=abc"), Cancellation);

        result.ShouldBe(ChangeEventSendResult.Delivered(204));
        var request = server.Requests.ShouldHaveSingleItem();
        request.RequestLine.ShouldBe("POST /hooks/T000/secret-token?code=abc HTTP/1.1");
        request.Headers["webhook-id"].ShouldBe("msg_0193a1b2c3d47e8f9a0b1c2d3e4f5a6b_default_1_1");
        request.Headers["webhook-timestamp"].ShouldBe("1796551200");
        request.Headers["webhook-signature"].ShouldBe("v1,AAAA v1,BBBB");
        request.Headers["User-Agent"].ShouldBe("2S-Platform-Webhooks/1");
        request.Headers["Content-Type"].ShouldBe("application/cloudevents-batch+json; charset=utf-8");
        request.Headers.ShouldNotContainKey("Cookie");
        Encoding.UTF8.GetString(request.Body).ShouldBe(Body);
    }

    // The trace context of the invocation (traceparent, tracestate, baggage) stays inside the platform: the request carries
    // the documented headers only, while the same request through a default handler would carry it.
    [Fact]
    public async Task APage_CarriesNoTraceContext_WhileTheInvocationIsTraced()
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Answer(204, "No Content"));
        using var activity = new Activity("DeliverChangeEvents").SetIdFormat(ActivityIdFormat.W3C).AddBaggage("organization", "northwind").Start();
        activity.TraceStateString = "platform=internal";

        await Sender().SendAsync(Request(server), Cancellation);

        server.Requests.ShouldHaveSingleItem().Headers.Keys.Order(StringComparer.OrdinalIgnoreCase).ShouldBe(
            ["Content-Length", "Content-Type", "Host", "User-Agent", "webhook-id", "webhook-signature", "webhook-timestamp"],
            Case.Insensitive);

        // the check means something: a client with the default propagator sends the context
        using var plain = new HttpClient(new SocketsHttpHandler());
        using var response = await plain.PostAsync($"http://127.0.0.1:{server.Port}/plain", new StringContent(Body), Cancellation);
        server.Requests.Last().Headers.ShouldContainKey("traceparent");
    }

    // Nor does Application Insights add its Request-Context (the platform's application id) or Request-Id.
    [Fact]
    public void TheChannels_TurnOffTheCorrelationHeadersOfApplicationInsights()
    {
        var provider = Provider(allowPrivateNetworks: false, timeoutSeconds: 10);
        var module = new DependencyTrackingTelemetryModule();
        module.SetComponentCorrelationHttpHeaders.ShouldBeTrue("its default");

        foreach (var configurator in provider.GetServices<ITelemetryModuleConfigurator>().Where(configurator => configurator.TelemetryModuleType == typeof(DependencyTrackingTelemetryModule)))
        {
            configurator.Configure(module, new ApplicationInsightsServiceOptions());
        }

        module.SetComponentCorrelationHttpHeaders.ShouldBeFalse();
    }

    [Theory]
    [InlineData(200, "OK", ChangeEventSendOutcome.Delivered)]
    [InlineData(202, "Accepted", ChangeEventSendOutcome.Delivered)]
    [InlineData(299, "Whatever", ChangeEventSendOutcome.Delivered)]
    [InlineData(410, "Gone", ChangeEventSendOutcome.Gone)]
    [InlineData(400, "Bad Request", ChangeEventSendOutcome.Failed)]
    [InlineData(404, "Not Found", ChangeEventSendOutcome.Failed)]
    [InlineData(429, "Too Many Requests", ChangeEventSendOutcome.Failed)]
    [InlineData(500, "Internal Server Error", ChangeEventSendOutcome.Failed)]
    public async Task TheStatus_DecidesTheOutcome(int status, string reason, ChangeEventSendOutcome outcome)
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Answer(status, reason));

        var result = await Sender().SendAsync(Request(server), Cancellation);

        result.Outcome.ShouldBe(outcome);
        result.Status.ShouldBe(status);
        result.Message.ShouldNotContain("secret-token");

        if (outcome == ChangeEventSendOutcome.Failed)
        {
            result.Message.ShouldBe($"The receiver answered {status}.");
        }
    }

    [Fact]
    public async Task ARedirect_IsNotFollowed()
    {
        await using var server = new LocalHttpServer(request => request.RequestLine.Contains("/elsewhere", StringComparison.Ordinal)
            ? LocalHttpServer.Answer(200, "OK")
            : LocalHttpServer.Answer(307, "Temporary Redirect", "Location: /elsewhere"));

        var result = await Sender().SendAsync(Request(server), Cancellation);

        result.Outcome.ShouldBe(ChangeEventSendOutcome.Failed);
        result.Status.ShouldBe(307);
        server.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task NoAnswerWithinTheTimeout_TimesOut()
    {
        await using var server = new LocalHttpServer(_ => null);
        var sending = Sender(timeoutSeconds: 3).SendAsync(Request(server), Cancellation);

        (await server.Arrived.WaitAsync(TimeSpan.FromSeconds(10), Cancellation)).ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(3));
        var result = await sending.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        result.ShouldBe(new ChangeEventSendResult(ChangeEventSendOutcome.TimedOut, null, "The receiver did not answer within 3 seconds."));
    }

    [Fact]
    public async Task TheCallersCancellation_IsNotATimeout()
    {
        await using var server = new LocalHttpServer(_ => null);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var sending = Sender().SendAsync(Request(server), cancellation.Token);

        (await server.Arrived.WaitAsync(TimeSpan.FromSeconds(10), Cancellation)).ShouldBeTrue();
        await cancellation.CancelAsync();

        (await Record.ExceptionAsync(() => sending)).ShouldBeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task AnswerHeadersOver16Kilobytes_Fail()
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Answer(200, "OK", $"X-Padding: {new string('a', 20 * 1024)}"));

        var result = await Sender().SendAsync(Request(server), Cancellation);

        result.Outcome.ShouldBe(ChangeEventSendOutcome.Failed);
        result.Status.ShouldBeNull();
        result.Message.ShouldBe("The request to hooks.example.com failed (ConfigurationLimitExceeded).");
    }

    [Fact]
    public async Task AHostWithoutAPublicAddress_IsRefused_WhenPrivateNetworksAreNotAllowed()
    {
        // a URL within the rules (https, port 443, a DNS name) whose name resolves to loopback only
        var result = await Sender(allowPrivateNetworks: false).SendAsync(Request("https://localhost/hooks/secret-token"), Cancellation);

        result.ShouldBe(new ChangeEventSendResult(ChangeEventSendOutcome.Refused, null, "The host localhost has no public address."));
    }

    // A URL stored while private networks were allowed (http, another port, an address) is not posted to once they are not:
    // the rules are checked again before each post, and the message names the host only.
    [Theory]
    [InlineData("http://127.0.0.1:{port}/hooks/secret-token", "it must use https.")]
    [InlineData("https://hooks.example.com:8443/hooks/secret-token", "it must use port 443.")]
    [InlineData("https://127.0.0.1/hooks/secret-token", "its host must be a DNS name, not an IP address.")]
    public async Task AUrlAgainstTheRulesOfNow_IsRefused_BeforeAnyConnection(string url, string reason)
    {
        await using var server = new LocalHttpServer(_ => LocalHttpServer.Answer(200, "OK"));

        var result = await Sender(allowPrivateNetworks: false).SendAsync(Request(url.Replace("{port}", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)), Cancellation);

        result.ShouldBe(new ChangeEventSendResult(
            ChangeEventSendOutcome.Refused,
            null,
            $"The URL of the webhook at hooks.example.com is not allowed: {reason} Give the webhook a URL that is."));
        server.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AConnectionThatFails_IsAFailureThatNamesTheHostOnly()
    {
        int port;

        await using (var closed = new LocalHttpServer(_ => null))
        {
            port = closed.Port;
        }

        var result = await Sender().SendAsync(Request($"http://127.0.0.1:{port}/hooks/secret-token"), Cancellation);

        result.Outcome.ShouldBe(ChangeEventSendOutcome.Failed);
        result.Status.ShouldBeNull();
        result.Message.ShouldBe("The request to hooks.example.com failed (ConnectionError).");
    }

    [Fact]
    public void TheHandler_UsesNoProxyRedirectCookieOrDecompression_AndConnectsOnlyToPublicAddresses()
    {
        using var handler = ChangeEventWebhookClient.CreateHandler(new ChangeEventWebhookOptions { TimeoutSeconds = 7 });

        handler.UseProxy.ShouldBeFalse();
        handler.AllowAutoRedirect.ShouldBeFalse();
        handler.UseCookies.ShouldBeFalse();
        handler.AutomaticDecompression.ShouldBe(DecompressionMethods.None);
        handler.MaxResponseHeadersLength.ShouldBe(16);
        handler.ConnectTimeout.ShouldBe(TimeSpan.FromSeconds(5), "a connection gets less than the answer");
        handler.ConnectCallback.ShouldNotBeNull();
        handler.ActivityHeadersPropagator.ShouldNotBeNull("the request is traced, without trace headers");

        using var local = ChangeEventWebhookClient.CreateHandler(new ChangeEventWebhookOptions { AllowPrivateNetworks = true, TimeoutSeconds = 3 });
        local.ConnectCallback.ShouldBeNull();
        local.AllowAutoRedirect.ShouldBeFalse();
        local.ConnectTimeout.ShouldBe(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void WebhookRequest_NamesNeitherItsUrlNorItsBody()
    {
        var request = Request("https://hooks.example.com/services/T000/B000/secret-token?code=abc");

        request.ToString().ShouldBe("msg_0193a1b2c3d47e8f9a0b1c2d3e4f5a6b_default_1_1 to hooks.example.com (0123456789abcdef)");
    }

    public void Dispose()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }
    }

    private static WebhookRequest Request(LocalHttpServer server, string path = "/hooks/secret-token")
    {
        return Request($"http://127.0.0.1:{server.Port}{path}");
    }

    private static WebhookRequest Request(string url)
    {
        return new WebhookRequest
        {
            Url = url,
            Host = "hooks.example.com",
            Fingerprint = "0123456789abcdef",
            MessageId = "msg_0193a1b2c3d47e8f9a0b1c2d3e4f5a6b_default_1_1",
            Timestamp = 1796551200,
            Signature = "v1,AAAA v1,BBBB",
            Body = Encoding.UTF8.GetBytes(Body),
        };
    }

    // The sender as the API registers it, with its own client, handler and timeout.
    private IWebhookSender Sender(bool allowPrivateNetworks = true, int timeoutSeconds = 10)
    {
        return Provider(allowPrivateNetworks, timeoutSeconds).GetRequiredService<IWebhookSender>();
    }

    private ServiceProvider Provider(bool allowPrivateNetworks, int timeoutSeconds)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ChangeEvents:Enabled"] = "true",
                ["ChangeEvents:Webhooks:AllowPrivateNetworks"] = allowPrivateNetworks ? "true" : "false",
                ["ChangeEvents:Webhooks:TimeoutSeconds"] = timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_time);
        services.AddLogging();
        services.AddChangeEvents(configuration);
        services.AddChangeEventDeliveryChannels(configuration);
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }
}
