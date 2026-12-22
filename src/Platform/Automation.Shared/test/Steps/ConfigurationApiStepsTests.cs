using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using _42.Platform.Automation.Shared.Steps;

namespace _42.Platform.Automation.Shared.UnitTests.Steps;

// The read of a resolved configuration over HTTP: the address below the client's base address with every segment
// escaped, the machine's key on the request, the content returned, and a failure with the path, the status and the body.
// A client over a fake handler; nothing leaves the process.
public sealed class ConfigurationApiStepsTests
{
    private static readonly Uri Api = new("http://api.test/api/");

    [Fact]
    public async Task ReadResolvedAsync_RequestsTheEscapedAddress_WithTheKeyOfTheMachine_AndReturnsTheContent()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """
            { "AnnotationKey": "rst.a b", "Version": 2, "Content": { "greeting": "Grüezi & \"welcome\"", "timeout": 30 } }
            """);
        using var client = new HttpClient(handler) { BaseAddress = Api };

        var content = await new ConfigurationApiSteps(client).ReadResolvedAsync("acme", "billing", "default", "rst.a b/c", "2s.key.secret", TestContext.Current.CancellationToken);

        content["greeting"]!.GetValue<string>().ShouldBe("Grüezi & \"welcome\"");
        content["timeout"]!.GetValue<int>().ShouldBe(30);
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri!.AbsoluteUri.ShouldBe("http://api.test/api/v1/acme/billing/default/configuration/rst.a%20b%2Fc/resolved");
        request.Headers.Authorization!.Scheme.ShouldBe("ApiKey");
        request.Headers.Authorization.Parameter.ShouldBe("2s.key.secret");

        // The key is on the request alone, so another machine's read of the same client sends its own.
        client.DefaultRequestHeaders.Authorization.ShouldBeNull();
    }

    // Detached from the answer, so a test can put it into a document of its own, e.g. an expected one.
    [Fact]
    public async Task ReadResolvedAsync_ReturnsTheContent_WithoutAParent()
    {
        using var client = new HttpClient(new FakeHandler(HttpStatusCode.OK, """{ "AnnotationKey": "rst.a", "Content": { "timeout": 30 } }""")) { BaseAddress = Api };

        var content = await new ConfigurationApiSteps(client).ReadResolvedAsync("acme", "billing", "default", "rst.a", "2s.key.secret", TestContext.Current.CancellationToken);

        content.Parent.ShouldBeNull();
        new JsonObject { ["resolved"] = content }.ToJsonString().ShouldBe("""{"resolved":{"timeout":30}}""");
    }

    [Fact]
    public async Task ReadResolvedAsync_OfAMissingConfiguration_ThrowsWithThePathTheStatusAndTheBody()
    {
        var handler = new FakeHandler(HttpStatusCode.NotFound, """{ "Message": "The configuration of rst.a has not been found." }""");
        using var client = new HttpClient(handler) { BaseAddress = Api };

        var exception = await Should.ThrowAsync<HttpRequestException>(
            () => new ConfigurationApiSteps(client).ReadResolvedAsync("acme", "billing", "default", "rst.a", "2s.key.secret", TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Message.ShouldBe("GET v1/acme/billing/default/configuration/rst.a/resolved gave 404 (NotFound): the status is not 200. The body: { \"Message\": \"The configuration of rst.a has not been found.\" }");
    }

    [Theory]
    [InlineData("""{ "AnnotationKey": "rst.a", "Version": 2 }""", "the answer has no object in \"Content\"")]
    [InlineData("""{ "AnnotationKey": "rst.a", "Content": [ 1, 2 ] }""", "the answer has no object in \"Content\"")]
    [InlineData("""[ { "Content": {} } ]""", "the answer is not a JSON object")]
    [InlineData("not JSON", "the answer is not a JSON object")]
    public async Task ReadResolvedAsync_OfAnAnswerWithoutAnObjectInContent_Throws(string body, string why)
    {
        using var client = new HttpClient(new FakeHandler(HttpStatusCode.OK, body)) { BaseAddress = Api };

        var exception = await Should.ThrowAsync<HttpRequestException>(
            () => new ConfigurationApiSteps(client).ReadResolvedAsync("acme", "billing", "default", "rst.a", "2s.key.secret", TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.Message.ShouldBe($"GET v1/acme/billing/default/configuration/rst.a/resolved gave 200 (OK): {why}. The body: {body}");
    }

    [Fact]
    public async Task ReadResolvedAsync_ShowsTheFirst500CharactersOfALongBody()
    {
        var body = new string('x', 700);
        using var client = new HttpClient(new FakeHandler(HttpStatusCode.InternalServerError, body)) { BaseAddress = Api };

        var exception = await Should.ThrowAsync<HttpRequestException>(
            () => new ConfigurationApiSteps(client).ReadResolvedAsync("acme", "billing", "default", "rst.a", "2s.key.secret", TestContext.Current.CancellationToken));

        exception.Message.ShouldEndWith($"The body: {new string('x', 500)}…");
    }

    // Answers every request with the status and the body (JSON), and keeps the requests.
    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
