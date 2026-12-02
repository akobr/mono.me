using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// An action of an application: POST /api/tenants/{key}/{action}. The checks before it, in their order, and its
// answers by the contract rules.
public class ActionTests
{
    private const string Things = $"/api/tenants/{SampleHost.RocketSkates}/things";
    private const string Pings = $"/api/tenants/{SampleHost.RocketSkates}/pings";

    [Fact]
    public async Task AnActionThatIsDone_AnswersItsResult_AndTheNewState()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();
        host.Advance(TimeSpan.FromSeconds(5));

        var answer = await host.PostAsync(Things, new { thing = SampleApp.Anvil }, session);

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Done","result":{"thing":"anvil","seats":23,"color":"#E8412C","department":"rocket-skates"},"state":{"startedAt":"2026-12-01T10:00:05Z","things":["anvil"],"pings":0},"now":"2026-12-01T10:00:05Z"}""");
    }

    [Fact]
    public async Task TheState_IsTheVisitorsOwn_InThatTenant_AndItsStartStays()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();

        await host.PostAsync(Things, new { thing = SampleApp.Anvil }, session);
        host.Advance(TimeSpan.FromSeconds(10));
        var second = await host.PostAsync(Things, new { thing = SampleApp.Piano }, session);

        second.Json.GetProperty("state").GetRawText().ShouldBe("""{"startedAt":"2026-12-01T10:00:00Z","things":["anvil","piano"],"pings":0}""");
        second.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:10Z");

        // The visitor reads the same state, another visitor and another tenant the empty one.
        (await host.TenantAsync(SampleHost.RocketSkates, session)).GetProperty("state").GetRawText().ShouldBe(second.Json.GetProperty("state").GetRawText());
        (await host.TenantAsync(SampleHost.TunnelPainting, session)).GetProperty("state").GetProperty("startedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        (await host.TenantAsync(SampleHost.RocketSkates, Guid.NewGuid())).GetProperty("state").GetProperty("things").GetArrayLength().ShouldBe(0);
        (await host.TenantAsync(SampleHost.RocketSkates)).GetProperty("state").GetProperty("things").GetArrayLength().ShouldBe(0);
        Sessions(host).Count.ShouldBe(1);
    }

    // A refusal is not an error: 200, the reason, and the state as it was. It starts no session.
    [Fact]
    public async Task AnActionThatTheApplicationRefuses_Is200_WithTheReason()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();

        var first = await host.PostAsync(Things, new { thing = SampleApp.Safe }, session);

        first.Status.ShouldBe(HttpStatusCode.OK);
        first.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"{{SampleApp.SafeRefusal}}","state":{"startedAt":null,"things":[],"pings":0},"now":"2026-12-01T10:00:00Z"}""");
        Sessions(host).Count.ShouldBe(0);

        await host.PostAsync(Things, new { thing = SampleApp.Anvil }, session);
        var later = await host.PostAsync(Things, new { thing = SampleApp.Safe }, session);

        later.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        later.Json.GetProperty("state").GetProperty("things").GetRawText().ShouldBe("""["anvil"]""");
    }

    // An input that is not on the action's list is 400. What was sent is neither kept nor answered.
    [Fact]
    public async Task AnInputThatIsNotOnTheList_Is400_AndIsNotEchoed()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();
        const string typed = "a rubber duck <script>alert(1)</script>";

        var answer = await host.PostAsync(Things, new { thing = typed }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Text.ShouldNotContain("rubber");
        answer.Text.ShouldNotContain("script");
        Sessions(host).Count.ShouldBe(0);
        host.Logs.Lines.ShouldNotContain(line => line.Text.Contains("rubber", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"thing":5}""", "application/json")]
    [InlineData("""{"thing":["anvil"]}""", "application/json")]
    [InlineData("""{"thing":"anvil""", "application/json")]
    [InlineData("anvil", "application/json")]
    [InlineData("null", "application/json")]
    [InlineData("", "application/json")]
    [InlineData("""{"thing":"anvil"}""", "text/plain")]
    [InlineData("thing=anvil", "application/x-www-form-urlencoded")]
    [InlineData("{}", "application/json")]
    public async Task ABodyThatIsNotTheInput_Is400(string body, string contentType)
    {
        await using var host = await SampleHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, Things) { Content = new StringContent(body, Encoding.UTF8, contentType) };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        Sessions(host).Count.ShouldBe(0);
    }

    // A content type that names another charset than UTF-8. The read would throw for it, with the caller's text in an
    // exception that goes to the log. It is 400 as any body that is not the input, and no line of the log.
    [Theory]
    [InlineData("the-anvil-charset")]
    [InlineData("windows-1252")]
    [InlineData("utf-16")]
    [InlineData("\"utf-8\"")]
    public async Task ABodyInAnotherCharset_Is400_AndIsNotInTheLog(string charset)
    {
        // The log as an application writes it: its appsettings.json keeps ASP.NET Core's lines of every request out,
        // which name the content type.
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning");
        var request = new HttpRequestMessage(HttpMethod.Post, Things) { Content = new StringContent("""{"thing":"anvil"}""") };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"application/json; charset={charset}");

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Text.ShouldNotContain(charset);
        Sessions(host).Count.ShouldBe(0);
        host.Logs.Of(LogLevel.Error).ShouldBeEmpty();
        host.Logs.Lines.ShouldNotContain(line => line.Text.Contains(charset, StringComparison.OrdinalIgnoreCase));
    }

    // An input is one or two ids, so a body over 16 KB is none. The server refuses to read it, which the test server
    // never does: this one runs on Kestrel. It is the same 400, and no line of the log.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABodyOverTheLimit_Is400_AndIsNotInTheLog(bool chunked)
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.RealServer = true);
        var session = Guid.NewGuid();

        var within = await host.SendAsync(Padded(15 * 1024, chunked), session.ToString());
        var over = await host.SendAsync(Padded(17 * 1024, chunked), session.ToString());

        within.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        over.Status.ShouldBe(HttpStatusCode.BadRequest);
        over.IsProblem.ShouldBeTrue();
        over.Code.ShouldBe("InvalidInput");
        (await host.TenantAsync(SampleHost.RocketSkates, session)).GetProperty("state").GetProperty("things").GetRawText().ShouldBe("""["anvil"]""");
        host.Logs.Of(LogLevel.Error).ShouldBeEmpty();
    }

    [Fact]
    public async Task ABodyWithoutOne_Is400()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.PostAsync(Things, null, Guid.NewGuid());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Fact]
    public async Task AnInput_IsReadWhateverTheCaseOfItsNames_AndMoreMembersAreIgnored()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.PostAsync(Things, new { Thing = SampleApp.Piano, note = "ignored" }, Guid.NewGuid());

        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        answer.Json.GetProperty("result").GetProperty("thing").GetString().ShouldBe("piano");
    }

    // An action without an input reads no body. A member of its result that is null is absent, as in the settings.
    [Fact]
    public async Task AnActionWithoutAnInput_TakesNoBody()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();

        var first = await host.PostAsync(Pings, null, session);
        var second = await host.SendAsync(new HttpRequestMessage(HttpMethod.Post, Pings) { Content = new StringContent("not json at all") }, session.ToString());

        first.Status.ShouldBe(HttpStatusCode.OK);
        first.Json.GetProperty("result").GetRawText().ShouldBe("""{"answer":"pong"}""");
        second.Json.GetProperty("state").GetProperty("pings").GetInt32().ShouldBe(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("0f8fad5bd9cb469fa16570867728950e")]
    public async Task AnActionWithoutASession_Is400(string? session)
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.PostAsync(Things, new { thing = SampleApp.Anvil }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString()!.ShouldContain("X-Exhibition-Session");
    }

    [Theory]
    [InlineData("Disabled", """{ "IsDisabled": true }""")]
    [InlineData("Scheduled", """{ "ValidFrom": "2027-01-01T00:00:00Z" }""")]
    [InlineData("Expired", """{ "ExpiresAt": "2026-11-30T00:00:00Z" }""")]
    public async Task ATenantThatIsNotInEffect_Is409_WithItsStatus_AndKeepsItsSettings(string status, string patch)
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Stage = stage => stage.PatchAnnotation(SampleHost.RocketSkates, JObject.Parse(patch)));

        foreach (var path in new[] { Things, Pings })
        {
            var answer = await host.PostAsync(path, new { thing = SampleApp.Anvil }, Guid.NewGuid());

            answer.Status.ShouldBe(HttpStatusCode.Conflict);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("TenantInactive");
            answer.Json.GetProperty("status").GetInt32().ShouldBe(409);
            answer.Json.GetProperty("tenantStatus").GetString().ShouldBe(status);
        }

        // The tenant is shown as it is, with what the application read, and the others work.
        var tenant = await host.TenantAsync(SampleHost.RocketSkates);
        tenant.GetProperty("status").GetString().ShouldBe(status);
        tenant.GetProperty("settings").GetProperty("seats").GetInt32().ShouldBe(23);
        (await host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration")).Status.ShouldBe(HttpStatusCode.OK);
        (await host.PostAsync($"/api/tenants/{SampleHost.TunnelPainting}/pings", null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        Sessions(host).Count.ShouldBe(1);
    }

    // The tenant, its status, the session, the input: the first check that fails answers.
    [Fact]
    public async Task TheChecks_RunInTheirOrder()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Stage = stage => stage.PatchAnnotation(SampleHost.TunnelPainting, new JObject { ["IsDisabled"] = true }));
        var nothing = new StringContent("not json", Encoding.UTF8, "text/plain");

        var unknown = await host.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/tenants/exe.acme.crm.nonsense/things") { Content = nothing });
        var inactive = await host.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/tenants/{SampleHost.TunnelPainting}/things") { Content = new StringContent("not json", Encoding.UTF8, "text/plain") });
        var noSession = await host.SendAsync(new HttpRequestMessage(HttpMethod.Post, Things) { Content = new StringContent("not json", Encoding.UTF8, "text/plain") });
        var noInput = await host.SendAsync(new HttpRequestMessage(HttpMethod.Post, Things) { Content = new StringContent("not json", Encoding.UTF8, "text/plain") }, Guid.NewGuid().ToString());

        (unknown.Status, unknown.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        (inactive.Status, inactive.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        (noSession.Status, noSession.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        noSession.Json.GetProperty("detail").GetString()!.ShouldContain("X-Exhibition-Session");
        (noInput.Status, noInput.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        noInput.Json.GetProperty("detail").GetString()!.ShouldContain("body");
    }

    // Two actions of one visitor at once never lose each other's work.
    [Fact]
    public async Task ActionsOfOneSessionAtOnce_AllCount()
    {
        await using var host = await SampleHost.StartAsync();
        var session = Guid.NewGuid();

        var answers = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => host.PostAsync(Pings, null, session)));

        answers.ShouldAllBe(answer => answer.Status == HttpStatusCode.OK);
        answers.Select(answer => answer.Json.GetProperty("state").GetProperty("pings").GetInt32()).Order().ShouldBe(Enumerable.Range(1, 40));
        (await host.TenantAsync(SampleHost.RocketSkates, session)).GetProperty("state").GetProperty("pings").GetInt32().ShouldBe(40);
    }

    // An action waits for its body and for the tenant's settings before it runs. Its answer is of one moment all the
    // same, the one at which it ran: the start of the session is not later than now.
    [Fact]
    public async Task AnActionThatWaitedForItsSettings_AnswersTheMomentAtWhichItRan()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);

        var caller = host.PostAsync(Things, new { thing = SampleApp.Anvil }, Guid.NewGuid());
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        host.Advance(TimeSpan.FromSeconds(7));
        host.Platform.Release();
        var answer = await caller;

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("state").GetProperty("startedAt").GetString().ShouldBe("2026-12-01T10:00:07Z");
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:07Z");
    }

    [Fact]
    public void TheNameOfAnAction_IsARouteSegment_AndMappedOnce()
    {
        Should.Throw<ArgumentException>(() => MapWith(actions => actions.Map("Leave Requests", context => context.Refused("no"))));
        Should.Throw<ArgumentException>(() => MapWith(actions => actions.Map("things/all", context => context.Refused("no"))));
        Should.Throw<ArgumentException>(() => MapWith(actions => actions.Map("{key}", context => context.Refused("no"))));
        Should.Throw<ArgumentException>(() => MapWith(actions => actions.Map(string.Empty, context => context.Refused("no"))));
        Should.Throw<ArgumentException>(() => MapWith(actions =>
        {
            actions.Map("pings", context => context.Refused("no"));
            actions.Map<SampleRequest>("pings", (context, _) => context.Refused("no"));
        }));

        Should.NotThrow(() => MapWith(actions => actions.Map("leave-requests", context => context.Refused("no"))));
    }

    private static SessionStore<SampleState> Sessions(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<SessionStore<SampleState>>();
    }

    // The drop of an anvil with a member that the action ignores, which makes the body a little longer than the
    // padding. chunked: without a Content-Length, so the server learns the length of the body only by reading it.
    private static HttpRequestMessage Padded(int padding, bool chunked)
    {
        var body = Encoding.UTF8.GetBytes($$"""{"thing":"anvil","padding":"{{new string('a', padding)}}"}""");
        var request = new HttpRequestMessage(HttpMethod.Post, Things) { Content = chunked ? new StreamContent(new MemoryStream(body)) : new ByteArrayContent(body) };

        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TransferEncodingChunked = chunked;

        return request;
    }

    private static void MapWith(Action<ActionMap<SampleSettings, SampleState>> map)
    {
        map(new ActionMap<SampleSettings, SampleState>());
    }
}
