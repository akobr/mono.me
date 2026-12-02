using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The rate limit: per client address, reads and actions apart, a 429 that says when to come back.
public sealed class RateLimitTests
{
    [Fact]
    public async Task Reads_AreLimited()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads; call++)
        {
            (await host.StatusOfAsync(Requests.Get("/api/things"))).ShouldBe(HttpStatusCode.OK);
        }

        (await host.StatusOfAsync(Requests.Get("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Actions_AreLimited()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.OK);
        }

        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // A page that polls must not use up the visitor's actions, and a visitor who clicks a lot can still read.
    [Fact]
    public async Task ReadsAndActions_AreTwoWindows()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads + 1; call++)
        {
            await host.StatusOfAsync(Requests.Get("/api/things"));
        }

        (await host.StatusOfAsync(Requests.Get("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Head_IsARead()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads; call++)
        {
            await host.StatusOfAsync(new HttpRequestMessage(HttpMethod.Head, "/api/things"));
        }

        (await host.StatusOfAsync(Requests.Get("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Rejection_IsAProblemThatSaysWhenToComeBack()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            await host.StatusOfAsync(Requests.Post("/api/things"));
        }

        using var response = await host.Client.SendAsync(Requests.Post("/api/things"));
        var problem = await response.ReadJsonAsync();

        // 429, not the limiter's own 503.
        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");

        problem.EnumerateObject().Select(member => member.Name).ShouldBe(["type", "title", "status", "code", "detail", "retryAfterSeconds"]);
        problem.GetProperty("type").GetString().ShouldBe("about:blank");
        problem.GetProperty("title").GetString().ShouldBe("Too Many Requests");
        problem.GetProperty("status").GetInt32().ShouldBe(429);
        problem.GetProperty("code").GetString().ShouldBe("RateLimited");

        var seconds = problem.GetProperty("retryAfterSeconds").GetInt32();
        seconds.ShouldBeInRange(1, 60);
        response.Header("Retry-After").ShouldBe($"{seconds}");
        problem.GetProperty("detail").GetString().ShouldBe(ExhibitionRateLimiter.Detail(seconds));
    }

    [Theory]
    [InlineData(1, "That is a lot of requests. Try again in 1 second.")]
    [InlineData(42, "That is a lot of requests. Try again in 42 seconds.")]
    public void Detail_CountsTheSeconds(int seconds, string expected)
    {
        ExhibitionRateLimiter.Detail(seconds).ShouldBe(expected);
    }

    // The SPA wakes a sleeping service with GET /. A 429 there would say nothing about whether the service is up.
    [Fact]
    public async Task Root_IsOutsideTheLimit()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads * 4; call++)
        {
            (await host.StatusOfAsync(Requests.Get("/"))).ShouldBe(HttpStatusCode.OK);
        }

        // And it took nothing from the window of the reads.
        for (var call = 0; call < ExhibitionTestHost.Reads; call++)
        {
            (await host.StatusOfAsync(Requests.Get("/api/things"))).ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Endpoint_OptsOutWithDisableRateLimiting()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads * 4; call++)
        {
            (await host.StatusOfAsync(Requests.Get("/api/free"))).ShouldBe(HttpStatusCode.OK);
        }
    }

    // The limit is on every request, not on the endpoints that asked for it: a scan of addresses that do not exist is
    // counted as well.
    [Fact]
    public async Task RequestWithoutAnEndpoint_IsCounted()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Reads; call++)
        {
            (await host.StatusOfAsync(Requests.Get($"/nothing/{call}"))).ShouldBe(HttpStatusCode.NotFound);
        }

        (await host.StatusOfAsync(Requests.Get("/nothing/more"))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // The test server has no remote address, as any server that does not tell one.
    [Fact]
    public async Task CallersWithoutAnAddress_ShareOneWindow()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            await host.StatusOfAsync(Requests.Post("/api/things"));
        }

        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: "203.0.113.7"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Limits_AreTheSpecsWithoutASetting()
    {
        await using var host = await ExhibitionTestHost.StartAsync(smallLimits: false);

        var limits = host.Services.GetRequiredService<IOptions<ExhibitionRateLimitOptions>>().Value;

        limits.ReadsPerMinute.ShouldBe(600);
        limits.ActionsPerMinute.ShouldBe(30);
    }

    [Theory]
    [InlineData("Exhibition:RateLimit:ReadsPerMinute")]
    [InlineData("Exhibition:RateLimit:ActionsPerMinute")]
    public async Task LimitBelowOne_StopsTheService(string setting)
    {
        var failure = await Should.ThrowAsync<OptionsValidationException>(async () =>
        {
            await using var host = await ExhibitionTestHost.StartAsync(settings: new Dictionary<string, string?> { [setting] = "0" });
        });

        failure.Message.ShouldContain($"{setting} must be at least 1.");
    }

    [Fact]
    public void Bucket_IsTheAddressAndTheKindOfRequest()
    {
        RateLimitBucket.Of(Context("GET")).ShouldBe(new RateLimitBucket(ClientAddress.Unknown, Reads: true));
        RateLimitBucket.Of(Context("HEAD")).ShouldBe(new RateLimitBucket(ClientAddress.Unknown, Reads: true));
        RateLimitBucket.Of(Context("POST")).ShouldBe(new RateLimitBucket(ClientAddress.Unknown, Reads: false));
        RateLimitBucket.Of(Context("DELETE")).ShouldBe(new RateLimitBucket(ClientAddress.Unknown, Reads: false));
    }

    private static DefaultHttpContext Context(string method)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        return context;
    }
}
