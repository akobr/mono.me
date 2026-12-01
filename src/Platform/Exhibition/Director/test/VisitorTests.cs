using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;
using _42.Platform.Exhibition.Director.Visitors;

using Microsoft.Extensions.Logging;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// Who may start a run: a signed-in person of the 2S Platform, by the token rules of the API itself. The tokens are
// signed by the test issuer, whose key set the fake publishes.
//
// Most tests ask with the restore of a run that never was: 401 says that the token was refused, 409 RunNotApplied
// that the visitor was let in. So one question changes nothing on the stage.
public class VisitorTests
{
    private const string NoRun = "run-none";

    // name of the case -> a token that the Director must refuse
    private static readonly Dictionary<string, Func<DirectorTestHost, string>> Refused = new()
    {
        ["another audience"] = host => host.Token(change: payload => payload["aud"] = "client_of_another_product"),
        ["no audience"] = host => host.Token(change: payload => payload.Remove("aud")),
        ["another issuer"] = host => host.Token(change: payload => payload["iss"] = "https://api.workos.com/user_management/client_other"),
        ["an issuer that only starts the same"] = host => host.Token(change: payload => payload["iss"] = TestTokens.Issuer + "/extra"),
        ["no issuer"] = host => host.Token(change: payload => payload.Remove("iss")),
        ["HS256 with the public key as the secret"] = host => host.Token(algorithm: "HS256"),
        ["RS384"] = host => host.Token(algorithm: "RS384"),
        ["PS256"] = host => host.Token(algorithm: "PS256"),
        ["no signature"] = host => host.Token(algorithm: "none"),
        ["act as an empty array"] = host => host.Token(change: payload => payload["act"] = new JsonArray()),
        ["act as an empty object"] = host => host.Token(change: payload => payload["act"] = new JsonObject()),
        ["act with the impersonator"] = host => host.Token(change: payload => payload["act"] = new JsonObject { ["sub"] = "admin@example.com" }),
        ["act as null"] = host => host.Token(change: payload => payload["act"] = null),
        ["act as a text"] = host => host.Token(change: payload => payload["act"] = "admin@example.com"),
        ["act twice"] = host => TestTokens.Sign(TestTokens.Payload(host.Clock.GetUtcNow()).ToJsonString().TrimEnd('}') + ""","act":{"sub":"admin@example.com"},"act":null}""", TestKey.First),
        ["expired for more than the skew"] = host => host.Token(change: payload => payload["exp"] = host.Clock.GetUtcNow().AddSeconds(-31).ToUnixTimeSeconds()),
        ["no exp"] = host => host.Token(change: payload => payload.Remove("exp")),
        ["not valid yet"] = host => host.Token(change: payload => payload["nbf"] = host.Clock.GetUtcNow().AddSeconds(31).ToUnixTimeSeconds()),
        ["the subject of a machine"] = host => host.Token(subject: "client_01MACHINE"),
        ["a subject that only holds user_"] = host => host.Token(subject: "not_user_01"),
        ["no subject"] = host => host.Token(change: payload => payload.Remove("sub")),
        ["signed by another key under the known key id"] = host => TestTokens.Sign(TestTokens.Payload(host.Clock.GetUtcNow()).ToJsonString(), TestKey.Second, keyId: TestKey.First.Id),
        ["a key that the issuer never published"] = host => host.Token(key: TestKey.Second),
        ["not a token"] = _ => "the-anvil-is-not-a-token",
        ["three empty parts"] = _ => "..",
    };

    // name of the case -> a token that the Director must accept
    private static readonly Dictionary<string, Func<DirectorTestHost, string>> Accepted = new()
    {
        ["a token of a signed-in person"] = host => host.Token(),
        ["another person"] = host => host.Token(TestTokens.OtherVisitor),
        ["the second listed audience"] = host => host.Token(change: payload => payload["aud"] = TestTokens.SecondAudience),
        ["a list of audiences with a listed one"] = host => host.Token(change: payload => payload["aud"] = new JsonArray("client_of_another_product", TestTokens.Audience)),
        ["the issuer with a trailing slash"] = host => host.Token(change: payload => payload["iss"] = TestTokens.Issuer + "/"),
        ["expired within the skew"] = host => host.Token(change: payload => payload["exp"] = host.Clock.GetUtcNow().AddSeconds(-29).ToUnixTimeSeconds()),
        ["valid from a moment inside the skew"] = host => host.Token(change: payload => payload["nbf"] = host.Clock.GetUtcNow().AddSeconds(29).ToUnixTimeSeconds()),
    };

    public static TheoryData<string> RefusedCases()
    {
        return new TheoryData<string>(Refused.Keys);
    }

    public static TheoryData<string> AcceptedCases()
    {
        return new TheoryData<string>(Accepted.Keys);
    }

    [Fact]
    public async Task AValidToken_StartsARun()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var token = host.Token();

        using var response = await host.PostRunAsync("kaboom", token);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        Text(await ReadJsonAsync(response), "state").ShouldBe(nameof(RunState.Applying));

        // the token is checked, and then forgotten: it is in no answer and in no line of the log
        await host.WaitForRunAsync(RunState.Applied);
        var everything = (await host.GetStageAsync()).ToJsonString() + host.Logs.Text;
        everything.ShouldNotContain(token);
        everything.ShouldNotContain(token.Split('.')[1]);
        everything.ShouldNotContain(TestTokens.Visitor);

        // and it never went on to the platform, which the Director calls as its machine only
        host.Platform!.Writes.ShouldAllBe(write => write.Authorization == $"ApiKey {FakePlatform.ApiKey}");
    }

    [Theory]
    [MemberData(nameof(AcceptedCases))]
    public async Task ATokenByTheRules_IsAccepted(string name)
    {
        await using var host = await DirectorTestHost.StartAsync();

        (await AskAsync(host, Accepted[name](host))).ShouldBe(HttpStatusCode.Conflict, name);
    }

    [Theory]
    [MemberData(nameof(RefusedCases))]
    public async Task ATokenAgainstTheRules_IsRefused(string name)
    {
        await using var host = await DirectorTestHost.StartAsync();
        var token = Refused[name](host);

        using var response = await PostRestoreAsync(host, new AuthenticationHeaderValue("Bearer", token));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, name);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        // one text for every refusal: why, is for the log, and the log has a word of it and not the token
        var problem = await ReadJsonAsync(response);
        problem.ToJsonString().ShouldBe("""{"type":"about:blank","title":"Unauthorized","status":401,"code":"Unauthorized","detail":"Sign in first. The stage door has a list."}""");
        host.Logs.Text.ShouldNotContain(token);

        // and a start is refused the same way, before anything else is looked at
        using var start = await host.PostRunAsync("no-such-scenario", token);
        start.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, name);
        host.Platform!.Writes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Basic dXNlcjpwYXNzd29yZA==")]
    [InlineData("Bearer")]
    [InlineData("ApiKey 2s.abc.def")]
    public async Task ARequestWithoutABearerToken_IsRefused(string? authorization)
    {
        await using var host = await DirectorTestHost.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/runs/{NoRun}/restore");

        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        Text(await ReadJsonAsync(response), "code").ShouldBe("Unauthorized");

        // no keys were read for it
        host.Platform!.KeyReads.ShouldBe(0);
    }

    [Fact]
    public async Task TheScheme_IsReadWhateverItsCase_AndTwoHeadersAreNone()
    {
        await using var host = await DirectorTestHost.StartAsync();

        using (var lowerCase = await PostRestoreAsync(host, new AuthenticationHeaderValue("bearer", host.Token())))
        {
            lowerCase.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/runs/{NoRun}/restore");
        request.Headers.TryAddWithoutValidation("Authorization", [$"Bearer {host.Token()}", $"Bearer {host.Token(TestTokens.OtherVisitor)}"]);

        using var twice = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        twice.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // A refusal needs no valid token, so anyone can cause one as often as the rate limit allows, and the log has a
    // daily cap. It gets one line a minute at most: the reason of the latest refusal, and how many there were since the
    // line before.
    [Fact]
    public async Task RefusedTokens_AreOneLineAMinuteInTheLog()
    {
        await using var host = await DirectorTestHost.StartAsync();

        for (var call = 0; call < 40; call++)
        {
            (await AskAsync(host, Refused["not a token"](host))).ShouldBe(HttpStatusCode.Unauthorized);
        }

        // the first refusal is written at once: the reason of a real token that does not pass is there to read
        RefusalLines(host).ShouldBe(["A visitor's token was refused: AnotherIssuer. Tokens refused since the last such line: 1"]);

        host.Clock.Advance(VisitorAuthenticator.RefusalLogInterval - TimeSpan.FromSeconds(1));
        (await AskAsync(host, Refused["not a token"](host))).ShouldBe(HttpStatusCode.Unauthorized);
        RefusalLines(host).Count.ShouldBe(1);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await AskAsync(host, Refused["the subject of a machine"](host))).ShouldBe(HttpStatusCode.Unauthorized);
        (await AskAsync(host, Refused["not a token"](host))).ShouldBe(HttpStatusCode.Unauthorized);

        RefusalLines(host).ShouldBe(
        [
            "A visitor's token was refused: AnotherIssuer. Tokens refused since the last such line: 1",
            "A visitor's token was refused: NotAUser. Tokens refused since the last such line: 41",
        ]);
    }

    // A token of another issuer is not a visitor's: the Director reads no keys for it.
    [Fact]
    public async Task ForATokenOfAnotherIssuer_NoKeysAreRead()
    {
        await using var host = await DirectorTestHost.StartAsync();

        (await AskAsync(host, Refused["another issuer"](host))).ShouldBe(HttpStatusCode.Unauthorized);
        (await AskAsync(host, Refused["not a token"](host))).ShouldBe(HttpStatusCode.Unauthorized);
        host.Platform!.KeyReads.ShouldBe(0);

        (await AskAsync(host, host.Token())).ShouldBe(HttpStatusCode.Conflict);
        host.Platform.KeyReads.ShouldBe(1);

        // the key set is kept: the next token reads nothing
        (await AskAsync(host, host.Token(TestTokens.OtherVisitor))).ShouldBe(HttpStatusCode.Conflict);
        host.Platform.KeyReads.ShouldBe(1);
    }

    // The issuer rotates a key in. The first token that names it is refused, and it makes the Director read the key
    // set again, as the API does.
    [Fact]
    public async Task AKeyThatTheSetDidNotHave_IsReadOnTheNextRequest()
    {
        await using var host = await DirectorTestHost.StartAsync();

        (await AskAsync(host, host.Token())).ShouldBe(HttpStatusCode.Conflict);
        host.Platform!.KeyReads.ShouldBe(1);

        host.Platform.Publish(TestKey.Second);
        (await AskAsync(host, host.Token(key: TestKey.Second))).ShouldBe(HttpStatusCode.Unauthorized);

        var watch = Stopwatch.StartNew();

        while (await AskAsync(host, host.Token(key: TestKey.Second)) != HttpStatusCode.Conflict)
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20), "the new key should be read within a moment");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        host.Platform.KeyReads.ShouldBe(2);

        // the old key still signs
        (await AskAsync(host, host.Token())).ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task WithoutTheKeys_NobodyIsLetInAndNobodyIsSignedOut()
    {
        await using var host = await DirectorTestHost.StartAsync();
        host.Platform!.KeysDown = true;

        // 503, not 401: the SPA must not take it for a session that ended
        using (var response = await host.PostRunAsync("kaboom"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

            var problem = await ReadJsonAsync(response);
            Text(problem, "code").ShouldBe("PlatformUnavailable");
            Text(problem, "detail").ShouldBe("The Director cannot check who you are right now. Try again in a moment.");
        }

        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));
        host.Platform.Writes.ShouldBeEmpty();

        // the keys are back
        host.Platform.KeysDown = false;
        var watch = Stopwatch.StartNew();

        while (await AskAsync(host, host.Token()) != HttpStatusCode.Conflict)
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20), "the keys should be read again within a moment");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    // The three GET routes take no credential and never look at one.
    [Theory]
    [InlineData("/")]
    [InlineData("/api/scenarios")]
    [InlineData("/api/stage")]
    public async Task TheGetRoutes_IgnoreAToken(string route)
    {
        await using var host = await DirectorTestHost.StartAsync();

        foreach (var authorization in new[] { null, "Bearer the-anvil-is-not-a-token", $"Bearer {Refused["expired for more than the skew"](host)}", "Basic dXNlcjpwYXNzd29yZA==" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, route);

            if (authorization is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, authorization);
            response.Headers.WwwAuthenticate.ShouldBeEmpty();
        }

        host.Platform!.KeyReads.ShouldBe(0);
    }

    // What the Director keeps of a visitor: a hash under a salt of this process, for the limits and the restore.
    [Fact]
    public void AVisitor_IsASaltedHash_ThatSaysNothingAboutThePerson()
    {
        var identity = new VisitorIdentity();
        var other = new VisitorIdentity();

        identity.Of(TestTokens.Visitor).ShouldBe(identity.Of(TestTokens.Visitor));
        identity.Of(TestTokens.Visitor).ShouldNotBe(identity.Of(TestTokens.OtherVisitor));
        identity.Of(TestTokens.Visitor).ShouldNotContain(TestTokens.Visitor, Case.Insensitive);
        identity.Of(TestTokens.Visitor).Length.ShouldBe(64);

        // another process, another salt: the hash names nobody outside this one
        other.Of(TestTokens.Visitor).ShouldNotBe(identity.Of(TestTokens.Visitor));
    }

    // What the log has of refused tokens, line by line.
    private static List<string> RefusalLines(DirectorTestHost host)
    {
        return host.Logs.Records
            .Where(record => record.Category == typeof(VisitorAuthenticator).FullName && record.Level == LogLevel.Information)
            .Select(record => record.Message)
            .ToList();
    }

    private static async Task<HttpStatusCode> AskAsync(DirectorTestHost host, string token)
    {
        using var response = await PostRestoreAsync(host, new AuthenticationHeaderValue("Bearer", token));
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> PostRestoreAsync(DirectorTestHost host, AuthenticationHeaderValue authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/runs/{NoRun}/restore");
        request.Headers.Authorization = authorization;
        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
