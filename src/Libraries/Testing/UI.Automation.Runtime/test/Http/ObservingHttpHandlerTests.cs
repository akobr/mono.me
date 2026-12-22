using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Http;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Http;

// The clients of TestScope.CreateHttpClient over a fake server, in a real scope without a browser: what an observation
// of kind http or mcp keeps in output.json, what it never keeps, and that the caller reads each answer as it was sent.
public sealed class ObservingHttpHandlerTests
{
    private const string Api = "https://api.example.test/api";
    private const string Mcp = "https://mcp.example.test/";

    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly ListLogger logger = new();
    private readonly FakeHttpHandler server = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Json_IsKeptAsJson_TextAsItsLines_AndABodyThatDoesNotParse_AsText()
    {
        server.Answer = (request, _) => Task.FromResult(request.Path switch
        {
            "/api/json" => FakeHttpHandler.Text(HttpStatusCode.OK, """{"AnnotationKey":"rst.a","Content":{"greeting":"Grüezi & \"welcome\"","timeout":30}}""", "application/json; charset=utf-8"),
            "/api/text" => FakeHttpHandler.Text(HttpStatusCode.OK, "first line\r\nsecond line\n", "text/plain"),
            "/api/broken" => FakeHttpHandler.Text(HttpStatusCode.BadGateway, "{ not json", "application/problem+json"),
            _ => FakeHttpHandler.Text(HttpStatusCode.OK, """{"a":1,"a":2}""", "application/json"),
        });
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        foreach (var path in new[] { "json", "text", "broken", "twice" })
        {
            await client.GetAsync(path, Cancellation);
        }

        Json(await EndAsync(scope)).ShouldBe(Expected("""
            {
              "GET /json": { "kind": "http", "status": 200, "contentType": "application/json", "body": { "AnnotationKey": "rst.a", "Content": { "greeting": "Grüezi & \"welcome\"", "timeout": 30 } } },
              "GET /text": { "kind": "http", "status": 200, "contentType": "text/plain", "body": [ "first line", "second line" ] },
              "GET /broken": { "kind": "http", "status": 502, "contentType": "application/problem+json", "body": "{ not json" },
              "GET /twice": { "kind": "http", "status": 200, "contentType": "application/json", "body": "{\"a\":1,\"a\":2}" }
            }
            """));
    }

    [Fact]
    public async Task ABinaryBody_AndABodyOverOneMebibyte_AreNotKept_AndTheCallerReadsBoth_FromAStreamThatCannotSeek()
    {
        var binary = Enumerable.Range(0, 10_000).Select(index => (byte)index).ToArray();
        var large = Encoding.UTF8.GetBytes(new string('a', ObservingHttpHandler.MaxBodyLength + 1));
        var limit = new string('b', ObservingHttpHandler.MaxBodyLength);
        server.Answer = (request, _) => Task.FromResult(request.Path switch
        {
            "/api/binary" => FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(binary), "application/octet-stream"),
            "/api/large" => FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(large), "text/plain"),
            _ => FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(Encoding.UTF8.GetBytes(limit)), "text/plain"),
        });
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        (await client.GetByteArrayAsync("binary", Cancellation)).ShouldBe(binary);
        using (var response = await client.GetAsync("large", HttpCompletionOption.ResponseHeadersRead, Cancellation))
        {
            (await response.Content.ReadAsByteArrayAsync(Cancellation)).ShouldBe(large);
        }

        (await client.GetStringAsync("limit", Cancellation)).ShouldBe(limit);

        var observations = (await EndAsync(scope)).ShouldHaveSingleItem().Observations;
        observations["GET /binary"]!.ToJsonString(Relaxed).ShouldBe("""{"kind":"http","status":200,"contentType":"application/octet-stream"}""");
        observations["GET /large"]!.ToJsonString(Relaxed).ShouldBe("""{"kind":"http","status":200,"contentType":"text/plain","bytes":1048577}""");
        observations["GET /limit"]!["body"]!.GetValue<string>().ShouldBe($"{new string('b', 1999)}…");
    }

    [Fact]
    public async Task Name_IsTheMethodAndThePathBelowTheBaseAddress_Unescaped_WithoutTheQuery_WithThePlaceholders()
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);
        scope.Placeholders.Set("organization", "acme-2");

        await client.GetAsync("v1/acme-2/my%20project/default/configuration/rst.a/resolved?version=3", Cancellation);
        await client.GetAsync("v1/acme-2/my%20project/default/configuration/rst.a/resolved?version=4#top", Cancellation);
        await client.DeleteAsync("v1/acme-2/machines/m-1", Cancellation);
        await client.GetAsync("https://status.example.test/health?probe=1", Cancellation);
        await client.GetAsync("https://user-value-10:password-value-11@status.example.test:8443/health?probe=2", Cancellation);
        await client.GetAsync("https://user-value-12:password-value-13@api.example.test/api/v1/ready", Cancellation);

        client.BaseAddress.ShouldBe(new Uri($"{Api}/"));
        server.Requests[0].Uri.AbsoluteUri.ShouldBe($"{Api}/v1/acme-2/my%20project/default/configuration/rst.a/resolved?version=3");
        (await EndAsync(scope)).ShouldHaveSingleItem().Observations.Select(pair => pair.Key).ShouldBe(
        [
            "GET /v1/<organization>/my project/default/configuration/rst.a/resolved",
            "GET /v1/<organization>/my project/default/configuration/rst.a/resolved #2",
            "DELETE /v1/<organization>/machines/m-1",
            "GET https://status.example.test/health",
            "GET https://status.example.test:8443/health",
            "GET /v1/ready",
        ]);
        var output = await ReadAsync(scope, OutputModelFile.FileName);
        foreach (var value in new[] { "user-value-10", "password-value-11", "user-value-12", "password-value-13" })
        {
            output.ShouldNotContain(value);
        }
    }

    [Fact]
    public async Task NoHeaderValue_NoQuery_AndNoRequestBody_AreKept_AndASecretOfAnAnswer_IsHidden_AlsoWhenItCameLater()
    {
        const string apiKey = "key-9f8e7d6c5b4a";
        const string sent = """{"password":"body-value-4"}""";
        server.Answer = (_, _) =>
        {
            var response = FakeHttpHandler.Text(HttpStatusCode.Created, $$"""{"apiKey":"{{apiKey}}","name":"build"}""", "application/json");
            response.Headers.Add("Set-Cookie", "session=cookie-value-1");
            response.Headers.Add("X-Trace", "trace-value-2");
            return Task.FromResult(response);
        };
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/machines?secret=query-value-3") { Content = new StringContent(sent, Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("ApiKey", "header-value-5");
        request.Headers.Add("X-Custom", "header-value-6");
        (await client.SendAsync(request, Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Created);
        scope.AddSecret(apiKey);

        var observations = (await EndAsync(scope)).ShouldHaveSingleItem().Observations;
        Json(observations).ShouldBe("""{"POST /v1/machines":{"kind":"http","status":201,"contentType":"application/json","body":{"apiKey":"***","name":"build"}}}""");
        var output = await ReadAsync(scope, OutputModelFile.FileName);
        foreach (var value in new[] { "cookie-value-1", "trace-value-2", "query-value-3", "body-value-4", "header-value-5", "header-value-6", apiKey })
        {
            output.ShouldNotContain(value);
        }

        var received = server.Requests.ShouldHaveSingleItem();
        received.Body.ShouldBe(sent);
        received.Headers.ShouldContain(("Authorization", "ApiKey header-value-5"));
    }

    [Fact]
    public async Task ATransportFailure_IsObserved_AndThrownAgain()
    {
        server.Answer = (_, _) => throw new HttpRequestException("Connection refused (api.example.test:443)");
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        (await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync("v1/auth/configuration", Cancellation))).Message.ShouldBe("Connection refused (api.example.test:443)");
        await Should.ThrowAsync<HttpRequestException>(() => client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_configuration"}}"""), Cancellation));

        Json(await EndAsync(scope)).ShouldBe(Expected("""
            {
              "GET /v1/auth/configuration": { "kind": "http", "error": "HttpRequestException: Connection refused (api.example.test:443)" },
              "tools/call get_configuration": { "kind": "mcp", "error": "HttpRequestException: Connection refused (api.example.test:443)" }
            }
            """));
    }

    [Fact]
    public async Task AFailureOfTheObserver_IsTheErrorOfItsObservation_WithTheContentType_AndTheCallGoesOn()
    {
        var bytes = Encoding.UTF8.GetBytes("plain text");
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(bytes), "text/plain; charset=no-such-charset"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        using var response = await client.GetAsync("v1/notes", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync(Cancellation)).ShouldBe(bytes);
        var observation = (await EndAsync(scope)).ShouldHaveSingleItem().Observations["GET /v1/notes"]!.AsObject();
        observation.Select(pair => pair.Key).ShouldBe(["kind", "status", "contentType", "error"]);
        observation["kind"]!.GetValue<string>().ShouldBe("http");
        observation["status"]!.GetValue<int>().ShouldBe(200);
        observation["contentType"]!.GetValue<string>().ShouldBe("text/plain");
        observation["error"]!.GetValue<string>().ShouldStartWith("InvalidOperationException: The character set provided in ContentType is invalid.");
    }

    // A body that is buffered and then cannot be decoded: the request goes as the caller made it.
    [Fact]
    public async Task ARequestBodyThatCannotBeDecoded_IsTheErrorOfACallOfKindHttp_AndTheRequestIsSent()
    {
        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Text(HttpStatusCode.OK, """{"jsonrpc":"2.0","id":1,"result":{"tools":[]}}""", "application/json"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(call));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=no-such-charset");

        using var response = await client.PostAsync("mcp", content, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        server.Requests.ShouldHaveSingleItem().Body.ShouldBe(call);
        var observation = (await EndAsync(scope)).ShouldHaveSingleItem().Observations["POST /mcp"]!.AsObject();
        observation.Select(pair => pair.Key).ShouldBe(["kind", "status", "contentType", "error"]);
        observation["kind"]!.GetValue<string>().ShouldBe("http");
        observation["contentType"]!.GetValue<string>().ShouldBe("application/json");
        observation["error"]!.GetValue<string>().ShouldStartWith("InvalidOperationException: The character set provided in ContentType is invalid.");
    }

    // The transport of the caller's own body: the exception of a send of it, with and without the observer, and nothing
    // reaches the server.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequestBodyThatBreaksMidway_FailsTheCall_WithItsException_AndIsNotSent(bool enabled)
    {
        await using var session = await StartAsync(enabled);
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);
        var content = new StreamContent(new BreakingStream(Encoding.UTF8.GetBytes("""{"jsonrpc":""")));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.PostAsync("v1/upload", content, Cancellation));

        exception.InnerException.ShouldBeOfType<IOException>().Message.ShouldBe(BreakingStream.Failure);
        server.Requests.ShouldBeEmpty();
        if (enabled)
        {
            Json(await EndAsync(scope)).ShouldBe($$$"""{"POST /v1/upload":{"kind":"http","error":"HttpRequestException: {{{exception.Message}}}"}}""");
        }
        else
        {
            scope.Output.Build(scope.Redact, scope.Placeholders).ShouldBeEmpty();
            await scope.EndAsync(TestOutcome.Passed);
        }
    }

    // An answer whose body breaks while the observer buffers it: the caller gets the transport's exception, as from its
    // own read without the observer, not an answer whose stream was read already.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerThatBreaksMidway_FailsTheCall_WithTheTransportsException_AndIsDisposed(bool enabled)
    {
        var stream = new BreakingStream(Encoding.UTF8.GetBytes("""{"timeout":"""));
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, stream, "application/json"));
        await using var session = await StartAsync(enabled);
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync("v1/broken", Cancellation));

        exception.InnerException.ShouldBeOfType<IOException>().Message.ShouldBe(BreakingStream.Failure);
        stream.Disposed.ShouldBeTrue();
        if (enabled)
        {
            Json(await EndAsync(scope)).ShouldBe($$$"""{"GET /v1/broken":{"kind":"http","status":200,"contentType":"application/json","error":"HttpRequestException: {{{exception.Message}}}"}}""");
        }
        else
        {
            scope.Output.Build(scope.Redact, scope.Placeholders).ShouldBeEmpty();
            await scope.EndAsync(TestOutcome.Passed);
        }
    }

    // With ResponseHeadersRead the observer still reads a JSON body before the call returns, so the call itself fails.
    [Fact]
    public async Task AnAnswerThatBreaksMidway_FailsTheCall_AlsoWithResponseHeadersRead()
    {
        var stream = new BreakingStream(Encoding.UTF8.GetBytes("first line\n"));
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, stream, "text/plain"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync("v1/lines", HttpCompletionOption.ResponseHeadersRead, Cancellation));

        exception.InnerException.ShouldBeOfType<IOException>();
        stream.Disposed.ShouldBeTrue();
        Json(await EndAsync(scope)).ShouldBe($$$"""{"GET /v1/lines":{"kind":"http","status":200,"contentType":"text/plain","error":"HttpRequestException: {{{exception.Message}}}"}}""");
    }

    [Fact]
    public async Task ACancellation_WhileTheAnswerIsRead_IsObserved_AndThrownAgain_AndTheAnswerIsDisposed()
    {
        var stream = new OneWayStream(Encoding.UTF8.GetBytes("the first part"), holdAtEnd: true);
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, stream, "text/plain"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var call = client.GetAsync("v1/slow", cancellation.Token);
        await stream.Held.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        await cancellation.CancelAsync();

        await Should.ThrowAsync<TaskCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(10), Cancellation));
        stream.Disposed.ShouldBeTrue();
        Json(await EndAsync(scope)).ShouldBe("""{"GET /v1/slow":{"kind":"http","status":200,"contentType":"text/plain","error":"TaskCanceledException: A task was canceled."}}""");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASynchronousSend_IsRefused_AlsoWithOutputOff_AndReachesNoServer(bool enabled)
    {
        await using var session = await StartAsync(enabled);
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);
        using var request = new HttpRequestMessage(HttpMethod.Get, "v1/sync");

        Should.Throw<NotSupportedException>(() => client.Send(request, Cancellation)).Message
            .ShouldBe("The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.");

        server.Requests.ShouldBeEmpty();
        scope.Output.Build(scope.Redact, scope.Placeholders).ShouldBeEmpty();
        await scope.EndAsync(TestOutcome.Passed);
    }

    [Fact]
    public async Task TheCaller_ReadsTheWholeAnswer_AfterTheObserver()
    {
        var body = $$"""{"items":[{{string.Join(',', Enumerable.Range(1, 2000))}}]}""";
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(Encoding.UTF8.GetBytes(body)), "application/json"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        using var response = await client.GetAsync("v1/items", HttpCompletionOption.ResponseHeadersRead, Cancellation);
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        using var reader = new StreamReader(stream);

        (await reader.ReadToEndAsync(Cancellation)).ShouldBe(body);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(body);
        var observed = (await EndAsync(scope)).ShouldHaveSingleItem().Observations["GET /v1/items"]!["body"]!["items"]!.AsArray();
        observed.Count.ShouldBe(200);
        observed[0]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task McpCalls_AreNamedByTheMethodAndTheTool_AndKeepTheirResult_WithoutTheArguments()
    {
        server.Answer = (request, _) => Task.FromResult(Answer(request, JsonNode.Parse(request.Body!)!["method"]!.GetValue<string>() switch
        {
            "initialize" => """{"protocolVersion":"2025-06-18","serverInfo":{"name":"2s"}}""",
            "tools/list" => """{"tools":[{"name":"get_configuration"}]}""",
            _ => """{"isError":false,"content":[{"type":"text","text":"{\"greeting\":\"Grüezi\"}"}]}""",
        }));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","clientInfo":{"name":"client-name-8"}}}"""), Cancellation);
        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":"two","method":"tools/list"}"""), Cancellation);
        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_configuration","arguments":{"key":"argument-value-7"}}}"""), Cancellation);

        Json(await EndAsync(scope)).ShouldBe(Expected("""
            {
              "initialize": { "kind": "mcp", "status": 200, "result": { "protocolVersion": "2025-06-18", "serverInfo": { "name": "2s" } } },
              "tools/list": { "kind": "mcp", "status": 200, "result": { "tools": [ { "name": "get_configuration" } ] } },
              "tools/call get_configuration": { "kind": "mcp", "status": 200, "result": { "isError": false, "content": [ { "type": "text", "text": "{\"greeting\":\"Grüezi\"}" } ] } }
            }
            """));
        var output = await ReadAsync(scope, OutputModelFile.FileName);
        output.ShouldNotContain("argument-value-7");
        output.ShouldNotContain("client-name-8");
    }

    [Fact]
    public async Task AnEventStream_IsReadToItsEnd_ForTheMessageWithTheRequestsId_ComparedAsJson()
    {
        const string events = """
            event: message
            data: {"jsonrpc":"2.0","method":"notifications/progress","params":{"progressToken":7,"progress":50}}

            data: {"jsonrpc":"2.0","id":"7","result":{"wrong":"a string id"}}

            data: {"jsonrpc":"2.0","id":7,"method":"sampling/createMessage","params":{}}

            event: message
            id: 1
            data: {"jsonrpc":"2.0","id":7,"result":{"isError":false,"content":[{"type":"text","text":"done"}]}}


            """;
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, new OneWayStream(Encoding.UTF8.GetBytes(events)), "text/event-stream"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        using var response = await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"export"}}"""), Cancellation);

        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(events);
        Json(await EndAsync(scope)).ShouldBe("""{"tools/call export":{"kind":"mcp","status":200,"result":{"isError":false,"content":[{"type":"text","text":"done"}]}}}""");
    }

    [Fact]
    public async Task AnErrorOfJsonRpc_IsTheRpcError()
    {
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Text(HttpStatusCode.OK, """{"jsonrpc":"2.0","id":"call-4","error":{"code":-32602,"message":"Unknown tool: nope"}}""", "application/json"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":"call-4","method":"tools/call","params":{"name":"nope"}}"""), Cancellation);

        Json(await EndAsync(scope)).ShouldBe("""{"tools/call nope":{"kind":"mcp","status":200,"rpcError":{"code":-32602,"message":"Unknown tool: nope"}}}""");
    }

    [Fact]
    public async Task ANotification_ARequestWithANullId_AndAnAnswerOfTheClient_AreNotObserved()
    {
        const string notification = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
        const string nullId = """{"jsonrpc":"2.0","id":null,"method":"tools/list"}""";
        const string answer = """{"jsonrpc":"2.0","id":"server-1","result":{}}""";
        server.Answer = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);
        await scope.StepAsync("Start the session", 1, Cancellation);

        (await client.PostAsync("mcp", Rpc(notification), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await client.PostAsync("mcp", Rpc(nullId), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await client.PostAsync("mcp", Rpc(answer), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        server.Requests.Select(request => request.Body).ShouldBe([notification, nullId, answer]);
        (await EndAsync(scope)).ShouldHaveSingleItem().Observations.Count.ShouldBe(0);
    }

    [Fact]
    public async Task AStreamThatEndsWithoutTheAnswer_IsAnError()
    {
        const string events = "data: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progress\":10}}\n\n";
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Text(HttpStatusCode.OK, events, "text/event-stream"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        using var response = await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"get_configuration"}}"""), Cancellation);

        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(events);
        Json(await EndAsync(scope)).ShouldBe("""{"tools/call get_configuration":{"kind":"mcp","status":200,"error":"the stream ended without an answer to the request"}}""");
    }

    [Fact]
    public async Task AnAnswerWithoutAMessageOfJsonRpc_KeepsItsBody_AsAnHttpCallDoes()
    {
        var first = true;
        server.Answer = (_, _) =>
        {
            var response = first
                ? FakeHttpHandler.Text(HttpStatusCode.Unauthorized, """{"error":"invalid_token"}""", "application/json")
                : new HttpResponseMessage(HttpStatusCode.Unauthorized);
            response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer", "resource_metadata=\"https://mcp.example.test/metadata-value-9\""));
            first = false;
            return Task.FromResult(response);
        };
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":1,"method":"initialize"}"""), Cancellation);
        await client.PostAsync("mcp", Rpc("""{"jsonrpc":"2.0","id":1,"method":"initialize"}"""), Cancellation);

        Json(await EndAsync(scope)).ShouldBe(Expected("""
            {
              "initialize": { "kind": "mcp", "status": 401, "contentType": "application/json", "body": { "error": "invalid_token" } },
              "initialize #2": { "kind": "mcp", "status": 401 }
            }
            """));
        (await ReadAsync(scope, OutputModelFile.FileName)).ShouldNotContain("metadata-value-9");
    }

    [Fact]
    public async Task AnOrdinaryJsonPost_AndJsonRpcThatIsNotJson_AreCallsOfKindHttp()
    {
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Text(HttpStatusCode.OK, """{"jsonrpc":"2.0","id":1,"result":{}}""", "application/json"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        await client.PostAsync("v1/organizations", Rpc("""{"name":"acme","jsonrpc":"1.0","method":"create","id":1}"""), Cancellation);
        await client.PostAsync("mcp", new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "text/plain"), Cancellation);

        (await EndAsync(scope)).ShouldHaveSingleItem().Observations.Select(pair => (pair.Key, pair.Value!["kind"]!.GetValue<string>()))
            .ShouldBe([("POST /v1/organizations", "http"), ("POST /mcp", "http")]);
    }

    [Fact]
    public async Task TheEventStreamOfAGet_PassesThroughUnread_AndTheCallReturnsBeforeItEnds()
    {
        const string events = "data: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\"}\n\n";
        var stream = new OneWayStream(Encoding.UTF8.GetBytes(events), holdAtEnd: true);
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Stream(HttpStatusCode.OK, stream, "text/event-stream"));
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        using var request = new HttpRequestMessage(HttpMethod.Get, "mcp");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancellation).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        stream.BytesRead.ShouldBe(0);
        await using var body = await response.Content.ReadAsStreamAsync(Cancellation);
        var buffer = new byte[1024];
        var read = await body.ReadAsync(buffer, Cancellation);
        stream.End();
        (await body.ReadAsync(buffer.AsMemory(read), Cancellation)).ShouldBe(0);
        Encoding.UTF8.GetString(buffer, 0, read).ShouldBe(events);
        Json(await EndAsync(scope)).ShouldBe("""{"GET /mcp":{"kind":"http","status":200,"contentType":"text/event-stream"}}""");
    }

    [Fact]
    public async Task TwoCallsAtOnce_GoToTheStepThatIsOpen_WhenTheirAnswerWasRead()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Answer = async (request, cancellationToken) =>
        {
            if (request.Path.EndsWith("/slow", StringComparison.Ordinal))
            {
                arrived.SetResult();
                await answer.Task.WaitAsync(cancellationToken);
            }

            return FakeHttpHandler.Text(HttpStatusCode.OK, $$"""{"path":"{{request.Path}}"}""", "application/json");
        };
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);

        await scope.StepAsync("Start both calls", 1, Cancellation);
        var slow = client.GetAsync("slow", Cancellation);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        await client.GetAsync("quick", Cancellation);
        await scope.StepAsync("Wait for the slow call", 2, Cancellation);
        answer.SetResult();
        await slow;

        (await EndAsync(scope)).Select(step => (step.Index, string.Join(", ", step.Observations.Select(pair => pair.Key))))
            .ShouldBe([(1, "GET /quick"), (2, "GET /slow")]);
    }

    [Fact]
    public async Task CreateHttpClient_NeedsAnAbsoluteHttpAddress_AndAScopeThatHasBegun_AndNotEnded()
    {
        await using var session = await StartAsync();
        var scope = TestScope.Create(session, TestData.Identity("Call"), new TestScopeOptions { Browser = false });

        Should.Throw<InvalidOperationException>(() => scope.CreateHttpClient(new Uri(Api), server)).Message.ShouldBe("The test scope has not begun (BeginAsync) or its start failed.");
        await scope.BeginAsync(Cancellation);
        Should.Throw<ArgumentException>(() => scope.CreateHttpClient(new Uri("v1/auth/configuration", UriKind.Relative), server)).Message
            .ShouldStartWith("The base address 'v1/auth/configuration' of an HTTP client is not an absolute http or https URL, e.g. http://127.0.0.1:7071/api.");
        Should.Throw<ArgumentException>(() => scope.CreateHttpClient(new Uri("ftp://files.example.test/api"), server));
        scope.CreateHttpClient(new Uri("http://127.0.0.1:7071/api")).BaseAddress.ShouldBe(new Uri("http://127.0.0.1:7071/api/"));
        scope.CreateHttpClient(new Uri("https://api.example.test/api/"), server).BaseAddress.ShouldBe(new Uri("https://api.example.test/api/"));
        await scope.EndAsync(TestOutcome.Passed);

        Should.Throw<InvalidOperationException>(() => scope.CreateHttpClient(new Uri(Api), new FakeHttpHandler())).Message
            .ShouldBe("The test scope has ended (EndAsync); it makes no more HTTP clients.");
    }

    [Fact]
    public async Task TheScope_DisposesItsClients_AtItsEnd_AndACallAfterTheLastStep_IsNotObserved_WithoutAWarning()
    {
        await using var session = await StartAsync();
        var started = logger.Entries.Count;
        var scope = await BeginAsync(session);
        var client = scope.CreateHttpClient(new Uri(Api), server);
        await scope.StepAsync("Read the configuration", 1, Cancellation);
        await client.GetAsync("v1/configuration", Cancellation);

        await scope.CompleteStepsAsync();
        (await client.GetAsync("v1/clean-up", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);
        server.Disposed.ShouldBeFalse();
        var steps = await EndAsync(scope);

        server.Disposed.ShouldBeTrue();
        await Should.ThrowAsync<ObjectDisposedException>(() => client.GetAsync("v1/late", Cancellation));
        server.Requests.Select(request => request.Path).ShouldBe(["/api/v1/configuration", "/api/v1/clean-up"]);
        steps.ShouldHaveSingleItem().Observations.Select(pair => pair.Key).ShouldBe(["GET /v1/configuration"]);
        logger.Entries.Skip(started).Where(entry => entry.Level >= LogLevel.Warning).Select(entry => entry.Text).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheScope_DisposesItsClients_AlsoWithoutEndAsync()
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session);
        scope.CreateHttpClient(new Uri(Api), server);

        await scope.DisposeAsync();

        server.Disposed.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => scope.CreateHttpClient(new Uri(Api), new FakeHttpHandler()));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task NothingIsObserved_WithOutputOff_NorInAScopeThatIsNotRecorded_AndTheClientWorks(bool enabled, bool record)
    {
        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";
        server.Answer = (_, _) => Task.FromResult(FakeHttpHandler.Text(HttpStatusCode.OK, """{"jsonrpc":"2.0","id":1,"result":{"tools":[]}}""", "application/json"));
        await using var session = await StartAsync(enabled);
        var scope = await BeginAsync(session, record);
        var client = scope.CreateHttpClient(new Uri(Mcp), server);

        (await client.GetStringAsync("v1/auth/configuration", Cancellation)).ShouldBe("""{"jsonrpc":"2.0","id":1,"result":{"tools":[]}}""");
        await client.PostAsync("mcp", Rpc(call), Cancellation);

        server.Requests.Select(request => request.Body).ShouldBe([null, call]);
        scope.Output.Build(scope.Redact, scope.Placeholders).ShouldBeEmpty();
        await scope.EndAsync(TestOutcome.Passed);
    }

    private static StringContent Rpc(string json)
    {
        // application/json; charset=utf-8, as an MCP client sends it.
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    // The JSON-RPC answer to the request: its id, and result.
    private static HttpResponseMessage Answer(FakeHttpHandler.ReceivedRequest request, string result)
    {
        var id = JsonNode.Parse(request.Body!)!["id"]!.ToJsonString();
        return FakeHttpHandler.Text(HttpStatusCode.OK, $$"""{"jsonrpc":"2.0","id":{{id}},"result":{{result}}}""", "application/json");
    }

    // An expected document as Json writes it.
    private static string Expected(string json)
    {
        return JsonNode.Parse(json)!.ToJsonString(Relaxed);
    }

    private static string Json(IReadOnlyList<OutputStep> steps)
    {
        return Json(steps.ShouldHaveSingleItem().Observations);
    }

    private static string Json(JsonObject observations)
    {
        return observations.ToJsonString(Relaxed);
    }

    private static async Task<TestScope> BeginAsync(AutomationSession session, bool record = true)
    {
        var scope = TestScope.Create(session, TestData.Identity("Call"), new TestScopeOptions { Browser = false, Record = record });
        await scope.BeginAsync(Cancellation);
        return scope;
    }

    // Ends the scope and reads the steps of its output.json.
    private async Task<IReadOnlyList<OutputStep>> EndAsync(TestScope scope)
    {
        await scope.EndAsync(TestOutcome.Passed);
        return OutputModelFile.Read(await ReadAsync(scope, OutputModelFile.FileName)).Steps;
    }

    private async Task<string> ReadAsync(TestScope scope, string fileName)
    {
        return await files.File.ReadAllTextAsync(files.Path.Combine(scope.Artifacts.Directory, fileName), Cancellation);
    }

    private Task<AutomationSession> StartAsync(bool output = true)
    {
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData($$"""
            {
              "Target": { "BaseUrl": "https://admin.example.test/", "SignIn": "None" },
              "Execution": { "Trace": "Off", "Screenshot": "Off", "Video": "Off" },
              "Output": { "Enabled": {{(output ? "true" : "false")}}, "Keep": "Always" },
              "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pw-1", "DisplayName": "Ada Lovelace" } ] }
            }
            """));
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });

        return AutomationSession.StartAsync(settings, new AutomationSessionOptions
        {
            FileSystem = files,
            TimeProvider = time,
            Logger = logger,
            RunId = "20261031-142500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(new FakeBrowserProvider()),
        });
    }
}
