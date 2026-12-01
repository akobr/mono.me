using System.Net;
using System.Text;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The one helper that writes a problem, as an endpoint and a middleware use it.
public sealed class ExhibitionProblemTests
{
    [Fact]
    public void Result_HoldsWhatItWillWrite()
    {
        var result = ExhibitionProblem.Result(404, "TenantNotFound", "No tenant has this key.").ShouldBeOfType<ExhibitionProblemResult>();

        result.StatusCode.ShouldBe(404);
        result.ContentType.ShouldBe("application/problem+json");
        result.Code.ShouldBe("TenantNotFound");
        result.Detail.ShouldBe("No tenant has this key.");
        result.Extensions.ShouldBeEmpty();
        result.RetryAfter.ShouldBeNull();
    }

    // Without a service around it, as in a unit test of an endpoint: the result still writes the shared JSON.
    [Fact]
    public async Task Result_WritesTheShapeInItsOrder()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await ExhibitionProblem.Result(409, "TenantInactive", "The contract is over.").ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(409);
        context.Response.ContentType.ShouldBe("application/problem+json");
        Body(context).ShouldBe(
            """{"type":"about:blank","title":"Conflict","status":409,"code":"TenantInactive","detail":"The contract is over."}""");
        context.Response.ContentLength.ShouldBe(Encoding.UTF8.GetByteCount(Body(context)));
    }

    [Fact]
    public async Task Extensions_FollowTheShapeAndAreWrittenByTheServicesJson()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/busy"));
        var text = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/problem+json");
        text.ShouldBe(
            """{"type":"about:blank","title":"Conflict","status":409,"code":"StageBusy","detail":"Another scenario is on stage.","stage":{"tenantKey":"exe.acme.crm.rocket-skates","status":"ScheduledLater","error":null,"readAt":"2026-12-01T10:00:03Z","settings":{"tickets.prefix":"BOOM","Seats":3}}}""");
    }

    [Theory]
    [InlineData("status")]
    [InlineData("code")]
    [InlineData("Detail")]
    [InlineData("retryAfterSeconds")]
    public void Extension_CannotReplaceAMemberOfTheShape(string name)
    {
        var extensions = new Dictionary<string, object?> { [name] = "mine" };

        Should.Throw<ArgumentException>(() => ExhibitionProblem.Result(400, "InvalidInput", "No.", extensions))
            .Message.ShouldContain($"'{name}'");
    }

    [Fact]
    public async Task TooManyRequests_SaysWhenToComeBackInTheHeaderAndTheBody()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/too-soon", origin: ExhibitionTestHost.Origin));
        var text = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Header("Retry-After").ShouldBe("12");
        response.Header("Access-Control-Expose-Headers").ShouldBe("Retry-After");
        text.ShouldBe(
            """{"type":"about:blank","title":"Too Many Requests","status":429,"code":"TooSoon","detail":"Give the stage a moment.","retryAfterSeconds":12}""");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.2, 1)]
    [InlineData(1, 1)]
    [InlineData(11.2, 12)]
    [InlineData(60, 60)]
    [InlineData(-5, 1)]
    public void RetryAfterSeconds_RoundsUpAndIsAtLeastOne(double seconds, int expected)
    {
        ExhibitionProblem.RetryAfterSeconds(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
    }

    [Fact]
    public async Task WriteAsync_ToAHeadRequest_WritesNoBody()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Head;
        context.Response.Body = new MemoryStream();

        await ExhibitionProblem.WriteAsync(context, 404, "NotFound", "Nothing lives at this address.");

        context.Response.StatusCode.ShouldBe(404);
        Body(context).ShouldBeEmpty();
    }

    private static string Body(DefaultHttpContext context)
    {
        return Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    }
}
