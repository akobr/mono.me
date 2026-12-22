using System.Net;
using System.Text;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// The API part of the target check (JourneyAutomationSetup.AnswerOfApiAsync) over a fake handler: only the API's auth
// configuration passes, and every other answer is named for the message. Plain TUnit tests, no target.
[Category(JourneyCategories.Checks)]
[Unreported]
public sealed class JourneyTargetCheckTests
{
    private const string Api = "http://127.0.0.1:7071/api/";

    [Test]
    [Arguments("application/json")]
    [Arguments("application/json; charset=utf-8")]
    public async Task TheAuthConfigurationOfTheApi_Passes(string contentType)
    {
        var handler = new FakeHandler(HttpStatusCode.OK, contentType, """{"Provider":"AuthKit","ClientId":"client_01","TokenExchange":{"Enabled":true}}""");

        await Assert.That(await AnswerOfAsync(handler)).IsNull();
        await Assert.That(handler.Requested?.ToString()).IsEqualTo($"{Api}v1/auth/configuration");
    }

    // The dev server of the admin UI answers every path with its index.html and 200, also the admin UI's address with /api.
    [Test]
    public async Task ThePageOfTheAdminUi_IsNamedByItsContentType()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, "text/html", "<!doctype html><html><body><div id=\"app\"></div></body></html>");

        await Assert.That(await AnswerOfAsync(handler)).IsEqualTo("200 with text/html, not the API's auth configuration");
    }

    [Test]
    public async Task AnAnswerWithoutAContentType_IsNamedSo()
    {
        await Assert.That(await AnswerOfAsync(new FakeHandler(HttpStatusCode.OK, null, "{}")))
            .IsEqualTo("200 with no content type, not the API's auth configuration");
    }

    [Test]
    [Arguments("""{"Message":"Hello"}""")]
    [Arguments("""{"Provider":42}""")]
    [Arguments("""["AuthKit"]""")]
    [Arguments("not JSON")]
    public async Task JsonThatIsNoAuthConfiguration_IsNamedSo(string body)
    {
        await Assert.That(await AnswerOfAsync(new FakeHandler(HttpStatusCode.OK, "application/json", body)))
            .IsEqualTo("200 with JSON that is not the API's auth configuration (an object with a string Provider)");
    }

    [Test]
    public async Task AnotherStatus_IsNamedWithItsReason()
    {
        await Assert.That(await AnswerOfAsync(new FakeHandler(HttpStatusCode.NotFound, "application/json", "{}")))
            .IsEqualTo("404 (Not Found)");
    }

    [Test]
    public async Task NoAnswerWithinTheTimeout_IsNamedWithTheTimeout()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, "application/json", """{"Provider":"AuthKit"}""") { Hangs = true };

        await Assert.That(await AnswerOfAsync(handler, timeoutMs: 50)).IsEqualTo("no answer within 50 ms (Target:ApiTimeoutMs)");
    }

    [Test]
    public async Task ATransportError_IsNamedWithItsMessage()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, null, string.Empty) { Error = new HttpRequestException("No connection could be made.") };

        await Assert.That(await AnswerOfAsync(handler)).IsEqualTo("the error No connection could be made.");
    }

    private static async Task<string?> AnswerOfAsync(FakeHandler handler, int timeoutMs = 5_000)
    {
        using var client = new HttpClient(handler) { BaseAddress = new Uri(Api) };
        return await JourneyAutomationSetup.AnswerOfApiAsync(client, timeoutMs, CancellationToken.None);
    }

    // One answer for every request; Hangs waits until the request is cancelled, Error fails it as the transport would.
    private sealed class FakeHandler(HttpStatusCode status, string? contentType, string body) : HttpMessageHandler
    {
        public bool Hangs { get; init; }

        public HttpRequestException? Error { get; init; }

        public Uri? Requested { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            if (Hangs)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (Error is not null)
            {
                throw Error;
            }

            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            if (contentType is not null)
            {
                content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }

            return new HttpResponseMessage(status) { Content = content, RequestMessage = request };
        }
    }
}
