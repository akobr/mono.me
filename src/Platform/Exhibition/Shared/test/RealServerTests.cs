using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The same pipeline on Kestrel, where a request has a connection with an address and a response has real framing.
// The test server has neither.
public sealed class RealServerTests
{
    private const string Visitor = "203.0.113.7";
    private const string Forged = "198.51.100.1";

    [Fact]
    public async Task Connection_IsTheClientWithoutAForwardedHeader()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address"));

        (await response.Content.ReadAsStringAsync()).ShouldBe("127.0.0.1");
    }

    [Fact]
    public async Task ForwardedHeader_OfTheConnection_NamesTheClient()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address", forwardedFor: $"{Forged}, {Visitor}"));

        (await response.Content.ReadAsStringAsync()).ShouldBe(Visitor);
    }

    [Fact]
    public async Task Limit_CountsPerForwardedAddress_AndAnswersAProblemWithCorsHeaders()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Visitor))).ShouldBe(HttpStatusCode.OK);
        }

        using var response = await host.Client.SendAsync(Requests.Post("/api/things", forwardedFor: $"{Forged}, {Visitor}", origin: ExhibitionTestHost.Origin));
        var problem = await response.ReadJsonAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        response.Content.Headers.ContentLength.ShouldNotBeNull().ShouldBeGreaterThan(0);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        response.Header("Retry-After").ShouldBe($"{problem.GetProperty("retryAfterSeconds").GetInt32()}");
        problem.GetProperty("code").GetString().ShouldBe("RateLimited");

        // The connection itself, which is the loopback here, has a window of its own.
        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Preflight_IsAnsweredWithoutABody()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        using var response = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST", headers: "content-type"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        response.Header("Access-Control-Max-Age").ShouldBe("3600");
    }

    [Fact]
    public async Task UnhandledException_AnswersTheFixed500()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/boom", origin: ExhibitionTestHost.Origin));
        var text = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        text.ShouldBe(
            """{"type":"about:blank","title":"Internal Server Error","status":500,"code":"InternalError","detail":"Something broke on our side. It is not you."}""");
    }

    [Fact]
    public async Task Head_OfAnUnknownAddress_HasTheStatusAndNoBody()
    {
        await using var host = await ExhibitionTestHost.StartAsync(realServer: true);

        using var response = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/nothing"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }
}
