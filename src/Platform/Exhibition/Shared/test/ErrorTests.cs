using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// What a service answers when no endpoint wrote the error: always a problem, always a fixed text.
public sealed class ErrorTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task UnhandledException_AnswersTheFixed500WithoutItsText(string environment)
    {
        await using var host = await ExhibitionTestHost.StartAsync(environment: environment);

        using var response = await host.Client.SendAsync(Requests.Get("/api/boom", origin: ExhibitionTestHost.Origin));
        var text = await response.Content.ReadAsStringAsync();
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        problem.EnumerateObject().Select(member => member.Name).ShouldBe(["type", "title", "status", "code", "detail"]);
        problem.GetProperty("title").GetString().ShouldBe("Internal Server Error");
        problem.GetProperty("status").GetInt32().ShouldBe(500);
        problem.GetProperty("code").GetString().ShouldBe("InternalError");
        problem.GetProperty("detail").GetString().ShouldBe("Something broke on our side. It is not you.");

        text.ShouldNotContain(ExhibitionTestHost.ExceptionText);
        text.ShouldNotContain("anvil");
        text.ShouldNotContain(nameof(InvalidOperationException));
        text.ShouldNotContain("   at ");

        // The SPA can read the problem: the error handler stands outside CORS, and the headers are still there.
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
    }

    [Fact]
    public async Task UnhandledException_GoesToTheLog()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        await host.StatusOfAsync(Requests.Get("/api/boom"));

        host.Logs.Records.ShouldContain(record =>
            record.Level == LogLevel.Error
            && record.Exception is InvalidOperationException
            && record.Exception.Message == ExhibitionTestHost.ExceptionText);
    }

    // The server refused to read the request, for example a body over its limit: the caller's status, a fixed text.
    [Fact]
    public async Task RequestThatTheServerRefused_KeepsItsStatusWithoutTheText()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/too-large"));
        var text = await response.Content.ReadAsStringAsync();
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        problem.GetProperty("status").GetInt32().ShouldBe(413);
        problem.GetProperty("code").GetString().ShouldBe(ExhibitionErrors.Describe(413).Code);
        problem.GetProperty("code").GetString().ShouldNotBe("InternalError");
        problem.GetProperty("detail").GetString().ShouldBe("The request was refused.");
        text.ShouldNotContain(ExhibitionTestHost.ExceptionText);
    }

    // Anyone can send a request that the server refuses, as often as the rate limit allows, and the log has a daily
    // cap: such a request is no line of it.
    [Fact]
    public async Task RequestThatTheServerRefused_IsNotInTheLog()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        (await host.StatusOfAsync(Requests.Get("/api/too-large"))).ShouldBe(HttpStatusCode.RequestEntityTooLarge);

        host.Logs.Records.ShouldNotContain(record => record.Level >= LogLevel.Warning);
        host.Logs.Records.ShouldNotContain(record => record.Exception != null);
        host.Logs.Records.ShouldNotContain(record => record.Message.Contains(ExhibitionTestHost.ExceptionText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnknownAddress_IsAProblem()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/nothing", origin: ExhibitionTestHost.Origin));
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        problem.GetProperty("title").GetString().ShouldBe("Not Found");
        problem.GetProperty("status").GetInt32().ShouldBe(404);
        problem.GetProperty("code").GetString().ShouldBe("NotFound");
        problem.GetProperty("detail").GetString().ShouldBe("Nothing lives at this address.");
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
    }

    [Fact]
    public async Task WrongMethod_IsAProblemThatKeepsTheAllowHeader()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/things"));
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        problem.GetProperty("code").GetString().ShouldBe("MethodNotAllowed");
        problem.GetProperty("detail").GetString().ShouldBe("This address does not take that method.");
        response.Header("Allow").ShouldBe("GET, POST");
    }

    // Minimal APIs answer a body they cannot read with a bare 400, and throw instead in Development. Here it is the
    // same problem in both.
    [Theory]
    [InlineData("Production", "{")]
    [InlineData("Development", "{")]
    [InlineData("Production", "")]
    [InlineData("Production", """{ "employee": "Wile", "days": "2" }""")]
    [InlineData("Development", """{ "employee": "Wile", "days": "2" }""")]
    [InlineData("Production", """{ "employee": "Wile", "days": 2.5 }""")]
    public async Task BodyThatCannotBeRead_IsInvalidInput(string environment, string body)
    {
        await using var host = await ExhibitionTestHost.StartAsync(environment: environment);

        using var response = await host.Client.SendAsync(Requests.PostBody("/api/things", body, "application/json"));
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        problem.GetProperty("code").GetString().ShouldBe("InvalidInput");
        problem.GetProperty("detail").GetString().ShouldBe("The request could not be read. Check its body.");
        host.Posts.ShouldBe(0);
    }

    [Fact]
    public async Task BodyThatIsNotJson_IsAProblem()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.PostBody("/api/things", "employee=Wile", "application/x-www-form-urlencoded"));
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        problem.GetProperty("code").GetString().ShouldBe("UnsupportedMediaType");
        problem.GetProperty("detail").GetString().ShouldBe("The body must be JSON.");
    }

    // A status that an endpoint or a middleware set without a body: the code is the phrase of the status in one word.
    [Theory]
    [InlineData(401, "Unauthorized", "Unauthorized")]
    [InlineData(403, "Forbidden", "Forbidden")]
    [InlineData(409, "Conflict", "Conflict")]
    [InlineData(503, "Service Unavailable", "ServiceUnavailable")]
    public async Task BareStatus_IsAProblem(int status, string title, string code)
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get($"/api/bare/{status}"));
        var problem = await response.ReadJsonAsync();

        ((int)response.StatusCode).ShouldBe(status);
        problem.GetProperty("title").GetString().ShouldBe(title);
        problem.GetProperty("status").GetInt32().ShouldBe(status);
        problem.GetProperty("code").GetString().ShouldBe(code);
        problem.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(400, "InvalidInput")]
    [InlineData(404, "NotFound")]
    [InlineData(405, "MethodNotAllowed")]
    [InlineData(418, "ImATeapot")]
    [InlineData(429, "RateLimited")]
    [InlineData(500, "InternalError")]
    [InlineData(502, "BadGateway")]
    [InlineData(599, "Error")]
    public void Describe_NamesEveryStatus(int status, string code)
    {
        ExhibitionErrors.Describe(status).Code.ShouldBe(code);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(204)]
    public async Task StatusThatIsNoError_StaysAsItIs(int status)
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get($"/api/bare/{status}"));

        ((int)response.StatusCode).ShouldBe(status);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Head_GetsTheStatusWithoutABody()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/nothing"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }
}
