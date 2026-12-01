using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;

using Microsoft.Extensions.Logging;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The routes of the Director as the SPA is built against them: the members of each answer in their order, and the
// problems with their codes.
public class EndpointTests
{
    private const string Origin = "https://exhibition.test";

    private static readonly Dictionary<string, string?> WithTheSpa = new() { ["Exhibition:Cors:AllowedOrigins:0"] = Origin };

    [Fact]
    public async Task TheRoot_SaysWhoAnswers_WithoutALookAtThePlatform()
    {
        using var host = DirectorTestHost.Create();

        var root = (await host.Client.GetFromJsonAsync<JsonNode>("/", TestContext.Current.CancellationToken))!.AsObject();

        Names(root).ShouldBe(["app", "version"]);
        Text(root, "app").ShouldBe("director");
        Text(root, "version").ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task TheScenarios_AreTheCatalogAsItWillBePlayed()
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var response = await host.Client.GetAsync("/api/scenarios", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();

        var answer = (await ReadJsonAsync(response)).AsObject();
        Names(answer).ShouldBe(["stage", "scenarios", "now"]);
        Compact(answer["stage"]).ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
        Text(answer, "now").ShouldBe("2026-12-01T10:00:00Z");

        var scenario = answer["scenarios"]![0]!.AsObject();
        Names(scenario).ShouldBe(["id", "title", "teaser", "story", "level", "summary", "holdSeconds", "available", "unavailable", "steps", "admin"]);
        Text(scenario, "id").ShouldBe("kaboom");
        Text(scenario, "level").ShouldBe("Application");
        scenario["holdSeconds"]!.GetValue<int>().ShouldBe(60);
        scenario["available"]!.GetValue<bool>().ShouldBeTrue();
        scenario["unavailable"].ShouldBeNull();

        var step = scenario["steps"]![0]!.AsObject();
        Names(step).ShouldBe(["id", "title", "explain", "outcome", "apply", "restore", "effects"]);
        Text(step, "outcome").ShouldBe("Accepted");
        Compact(step["apply"]).ShouldBe(
            """{"method":"PATCH","path":"/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm","contentType":"application/json-patch+json","body":[{"op":"replace","path":"/crm/tickets/prefix","value":"KABOOM"}]}""");
        Compact(step["restore"]).ShouldBe(
            """{"method":"PATCH","path":"/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm","contentType":"application/json-patch+json","body":[{"op":"replace","path":"/crm/tickets/prefix","value":"BOOM"}]}""");

        var effect = step["effects"]![0]!.AsObject();
        Names(effect).ShouldBe(["app", "tenants", "baseline", "expect", "unchanged", "note"]);
        Compact(effect["baseline"]).ShouldBe("""{"tickets.prefix":"BOOM","tickets.numberFormat":"BOOM-000000"}""");
        Compact(effect["expect"]).ShouldBe("""{"tickets.prefix":"KABOOM","tickets.numberFormat":"KABOOM-000000"}""");
        Compact(effect["tenants"]).ShouldBe("""["exe.acme.crm.rocket-skates","exe.acme.crm.tunnel-painting"]""");
        Compact(effect["unchanged"]).ShouldBe("""["exe.globex.crm.talent-acquisition"]""");

        Compact(scenario["admin"]![0]).ShouldBe("""{"label":"Compare the stage with default","path":"modeling/compare?key=usg.acme.crm&to=default"}""");

        // the other two kinds of a write, and a step that the platform must refuse
        var scenarios = answer["scenarios"]!.AsArray();
        Compact(Find(scenarios, "contract-over")["steps"]![0]!["apply"]).ShouldBe(
            """{"method":"PATCH","path":"/v1/fourth-wall/toons-and-tyrants/stage/annotations/exe.acme.crm.rocket-skates","contentType":"application/merge-patch+json","body":{"IsDisabled":true}}""");
        Compact(Find(scenarios, "west-coast")["steps"]![0]!["restore"]).ShouldBe(
            """{"method":"PUT","path":"/v1/fourth-wall/toons-and-tyrants/stage/key-values/globex.takeover.target","contentType":"application/json","body":{"Value":"East Coast","ContentType":"text/plain"}}""");

        var refused = Find(scenarios, "nine-lives")["steps"]![0]!.AsObject();
        Text(refused, "outcome").ShouldBe("Refused");
        refused.ContainsKey("restore").ShouldBeTrue();
        refused["restore"].ShouldBeNull();
        refused["effects"]!.AsArray().ShouldBeEmpty();

        // numbers keep the form of the catalog: the gravity of zero is 0, not 0.0
        Compact(Find(scenarios, "gravity-on")["steps"]![0]!["effects"]![0]!["baseline"]).ShouldBe("""{"simulation.gravity":0}""");
        Compact(Find(scenarios, "gravity-on")["steps"]![0]!["effects"]![0]!["expect"]).ShouldBe("""{"simulation.gravity":9.81}""");
    }

    [Fact]
    public async Task TheStage_HasItsMembersInTheirOrder_AlsoForARun()
    {
        await using var host = await DirectorTestHost.StartAsync();

        using (var response = await host.Client.GetAsync("/api/stage", TestContext.Current.CancellationToken))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Headers.CacheControl!.NoStore.ShouldBeTrue();

            // a stage that nobody has played on
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .ShouldBe("""{"state":"Free","live":false,"run":null,"recent":[],"now":"2026-12-01T10:00:00Z"}""");
        }

        // the start answers the run itself, as the stage then shows it
        using var started = await host.PostRunAsync("kaboom");
        var first = (await ReadJsonAsync(started)).AsObject();
        Names(first).ShouldBe(["id", "scenario", "state", "restoring", "startedAt", "appliedAt", "restoresAt", "restoredAt", "error", "steps"]);
        Compact(first["steps"]).ShouldBe("""[{"id":"prefix","outcome":"Accepted","state":"Pending","apply":null,"restore":null}]""");

        var stage = (await host.WaitForRunAsync(RunState.Applied)).AsObject();
        Names(stage).ShouldBe(["state", "live", "run", "recent", "now"]);

        var run = stage["run"]!.AsObject();
        Names(run).ShouldBe(Names(first));

        var step = run["steps"]![0]!.AsObject();
        Names(step).ShouldBe(["id", "outcome", "state", "apply", "restore"]);

        var record = step["apply"]!.AsObject();
        Names(record).ShouldBe(["request", "response", "durationMs", "attempts", "version", "at"]);
        Names(record["request"]!.AsObject()).ShouldBe(["method", "path", "contentType", "body"]);
        Names(record["response"]!.AsObject()).ShouldBe(["status", "code", "message"]);
    }

    [Theory]
    [InlineData("application/json", "")]
    [InlineData("application/json", "{}")]
    [InlineData("application/json", """{"scenario":""}""")]
    [InlineData("application/json", """{"scenario":5}""")]
    [InlineData("application/json", "{\"scenario\":\"kaboom\",")]
    [InlineData("application/json", "[\"kaboom\"]")]
    [InlineData("text/plain", "kaboom")]
    public async Task AStartWithoutAScenario_IsInvalidInput(string contentType, string body)
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = new StringContent(body, Encoding.UTF8, contentType) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token());

        using var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        Compact(await ReadJsonAsync(response)).ShouldBe(
            """{"type":"about:blank","title":"Bad Request","status":400,"code":"InvalidInput","detail":"Name a scenario: { \"scenario\": \"kaboom\" }."}""");

        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));
    }

    // A content type that names another charset than UTF-8. The read of the body would throw for it, with the caller's
    // text in an exception that goes to the log. It is the 400 of every body that is no start, and no line of the log.
    [Theory]
    [InlineData("the-anvil-charset")]
    [InlineData("windows-1252")]
    [InlineData("utf-16")]
    [InlineData("\"utf-8\"")]
    public async Task AStartInAnotherCharset_IsInvalidInput_AndIsNotInTheLog(string charset)
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = new StringContent("""{"scenario":"kaboom"}""") };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"application/json; charset={charset}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token());

        using var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        Text(await ReadJsonAsync(response), "code").ShouldBe("InvalidInput");

        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));
        host.Logs.Records.ShouldNotContain(record => record.Level >= LogLevel.Error);
        host.Logs.Text.ShouldNotContain(charset, Case.Insensitive);
    }

    // The scenario is the only thing a visitor chooses, and it is an id of the catalog or nothing.
    [Theory]
    [InlineData("no-such-scenario")]
    [InlineData("KABOOM")]
    [InlineData("_baseline")]
    [InlineData("../kaboom")]
    public async Task AScenarioThatTheCatalogDoesNotHave_IsNotFound(string scenario)
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var response = await host.PostRunAsync(scenario);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Compact(await ReadJsonAsync(response)).ShouldBe(
            """{"type":"about:blank","title":"Not Found","status":404,"code":"ScenarioNotFound","detail":"The catalog is short, and that scenario is not in it."}""");

        // what the visitor typed is in no answer and in no line of the log
        host.Logs.Text.ShouldNotContain(scenario);
        host.Platform!.Writes.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARouteThatIsNotThere_AndAMethodThatIsNotAllowed_AreProblemsToo()
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var unknown = await host.Client.GetAsync("/api/runs/run-0001", TestContext.Current.CancellationToken);
        unknown.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        unknown.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        using var wrongMethod = await host.Client.DeleteAsync("/api/stage", TestContext.Current.CancellationToken);
        wrongMethod.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        Text(await ReadJsonAsync(wrongMethod), "code").ShouldBe("MethodNotAllowed");
    }

    // The SPA is another origin, and its two POST calls carry a token: the preflight allows the header, and a refusal
    // of the Director still reaches the page.
    [Fact]
    public async Task TheSpa_MaySendItsTokenFromAnotherOrigin()
    {
        await using var host = await DirectorTestHost.StartAsync(WithTheSpa);

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/runs");
        preflight.Headers.Add("Origin", Origin);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var allowed = await host.Client.SendAsync(preflight, TestContext.Current.CancellationToken);
        allowed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        allowed.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([Origin]);
        string.Join(',', allowed.Headers.GetValues("Access-Control-Allow-Headers")).ShouldContain("authorization", Case.Insensitive);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = new StringContent("""{"scenario":"kaboom"}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", Origin);

        using var refused = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        refused.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([Origin]);

        // and a limit of the Director tells the page how long to wait
        using var started = await PostAsync(host, "kaboom");
        started.StatusCode.ShouldBe(HttpStatusCode.Created);
        await host.WaitForRunAsync(RunState.Applied);
        using var putBack = await host.PostRestoreAsync(Text(await ReadJsonAsync(started), "id")!);
        await host.WaitForStageAsync(stage => stage["run"] is null, "the run ended");

        using var tooSoon = await PostAsync(host, "gravity-on");
        tooSoon.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        string.Join(',', tooSoon.Headers.GetValues("Access-Control-Expose-Headers")).ShouldContain("Retry-After", Case.Insensitive);
        Compact(await ReadJsonAsync(tooSoon)).ShouldBe(
            """{"type":"about:blank","title":"Too Many Requests","status":429,"code":"TooSoon","detail":"The stage needs a breath between two runs.","retryAfterSeconds":20}""");
    }

    private static async Task<HttpResponseMessage> PostAsync(DirectorTestHost host, string scenario)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = new StringContent($$"""{"scenario":"{{scenario}}"}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", Origin);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token());

        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static IEnumerable<string> Names(JsonObject value)
    {
        return value.Select(member => member.Key);
    }

    private static JsonNode Find(JsonArray scenarios, string id)
    {
        return scenarios.Single(scenario => Text(scenario, "id") == id)!;
    }
}
