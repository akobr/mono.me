using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The order of the pipeline: forwarded headers, CORS, the rate limiter, the endpoints. Each test holds one neighbor
// in its place, by what a caller sees.
public sealed class MiddlewareOrderTests
{
    private const string Visitor = "203.0.113.7";
    private const string Neighbor = "203.0.113.8";

    [Fact]
    public async Task ForwardedHeaders_ComeBeforeTheEndpoints()
    {
        await using var host = await ExhibitionTestHost.StartAsync(behindIngress: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address", forwardedFor: Visitor));

        (await response.Content.ReadAsStringAsync()).ShouldBe(Visitor);
    }

    // Every connection comes from the ingress. The limit still counts per visitor, so the limiter saw the header's
    // address.
    [Fact]
    public async Task ForwardedHeaders_ComeBeforeTheLimiter()
    {
        await using var host = await ExhibitionTestHost.StartAsync(behindIngress: true);

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Visitor))).ShouldBe(HttpStatusCode.OK);
        }

        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Visitor))).ShouldBe(HttpStatusCode.TooManyRequests);
        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Neighbor))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cors_ComesBeforeTheLimiter_SoAPreflightIsNotCounted()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions + ExhibitionTestHost.Reads + 3; call++)
        {
            (await host.StatusOfAsync(Requests.Preflight("/api/things", "POST"))).ShouldBe(HttpStatusCode.NoContent);
        }

        // The whole window of actions is still there.
        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things", origin: ExhibitionTestHost.Origin))).ShouldBe(HttpStatusCode.OK);
        }

        (await host.StatusOfAsync(Requests.Post("/api/things", origin: ExhibitionTestHost.Origin))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Cors_ComesBeforeTheLimiter_SoA429CarriesTheCorsHeaders()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            await host.StatusOfAsync(Requests.Post("/api/things", origin: ExhibitionTestHost.Origin));
        }

        using var response = await host.Client.SendAsync(Requests.Post("/api/things", origin: ExhibitionTestHost.Origin));

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        response.Header("Access-Control-Expose-Headers").ShouldBe("Retry-After");
    }

    [Fact]
    public async Task Limiter_ComesBeforeTheEndpoints_SoARefusedRequestRunsNothing()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        for (var call = 0; call < ExhibitionTestHost.Actions + 4; call++)
        {
            await host.StatusOfAsync(Requests.Post("/api/things"));
        }

        host.Posts.ShouldBe(ExhibitionTestHost.Actions);
    }

    // The Director asks for a visitor. Its authentication and authorization come after the shared pipeline, so their
    // refusal is counted, is a problem, and can be read by the SPA.
    [Fact]
    public async Task ServicesOwnMiddleware_ComesAfterTheLimiter()
    {
        await using var host = await ExhibitionTestHost.StartAsync(
            services: services =>
            {
                services.AddAuthentication(NobodyAuthenticationHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, NobodyAuthenticationHandler>(NobodyAuthenticationHandler.SchemeName, null);
                services.AddAuthorization();
            },
            pipeline: app =>
            {
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapPost("/api/runs", () => "run").RequireAuthorization();
            });

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            using var response = await host.Client.SendAsync(Requests.Post("/api/runs", origin: ExhibitionTestHost.Origin));
            var problem = await response.ReadJsonAsync();

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
            problem.GetProperty("code").GetString().ShouldBe("Unauthorized");
            response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        }

        (await host.StatusOfAsync(Requests.Post("/api/runs", origin: ExhibitionTestHost.Origin))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // A preflight is answered by CORS alone: no endpoint takes OPTIONS, and none has to.
    [Fact]
    public async Task Preflight_NeverReachesTheEndpoints()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
        host.Posts.ShouldBe(0);
    }
}
