using System.Net;

using _42.Platform.Exhibition.Apps.Shared;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// The CRM while the platform fails: it works from what it read before, says so, and tells nothing of what the
// platform answered. And its start: without the platform it runs and answers 503, with a wrong key it stops.
public class PlatformTests
{
    private static readonly string[] PlatformsWords = ["anvil fell", "SecretSauce", "line 42", "fuse box", "InvalidOperationException", "127.0.0.1"];

    [Fact]
    public async Task WithASnapshot_TheDeskWorksOn_AndTheTenantsAreStale()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        await host.TenantsAsync();

        host.Platform.FailEverything();
        host.Advance(ExhibitionAppHost.PastIdle);

        var tenants = await host.GetAsync("/api/tenants", session);
        var configuration = await host.GetAsync($"/api/tenants/{CrmHost.RocketSkates}/configuration");
        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        tenants.Status.ShouldBe(HttpStatusCode.OK);
        tenants.Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            tenant.GetProperty("read").GetProperty("stale").GetBoolean()
            && tenant.GetProperty("read").GetProperty("readAt").GetString() == "2026-12-01T10:00:00Z"
            && tenant.GetProperty("read").GetProperty("error").GetProperty("code").GetString() == PlatformFailure.UnavailableCode
            && JsonValues.Has(tenant, "settings"));
        configuration.Json.GetProperty("stale").GetBoolean().ShouldBeTrue();
        ticket.Json.GetProperty("result").GetProperty("number").GetString().ShouldBe("BOOM-000001");

        ShouldTellNothing(tenants, configuration, ticket);

        // When the platform is back, the next read is fresh again.
        host.Platform.Recover();
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.TenantsAsync()).ShouldAllBe(tenant => !tenant.GetProperty("read").GetProperty("stale").GetBoolean());
    }

    [Fact]
    public async Task WithoutASnapshot_ATenantHasItsError_AndTheDeskAnswers503()
    {
        await using var host = await CrmHost.StartAsync();
        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);

        var tenants = await host.GetAsync("/api/tenants");
        var configuration = await host.GetAsync($"/api/tenants/{CrmHost.RocketSkates}/configuration");
        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, Guid.NewGuid());

        tenants.Status.ShouldBe(HttpStatusCode.OK);
        tenants.Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            !JsonValues.Has(tenant, "settings")
            && tenant.GetProperty("read").GetRawText() == $$$"""{"version":null,"etag":null,"readAt":null,"stale":false,"error":{"code":"PlatformUnavailable","message":"{{{PlatformFailure.Unavailable.Message}}}"}}""");

        foreach (var answer in new[] { configuration, ticket })
        {
            answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("PlatformUnavailable");
        }

        ShouldTellNothing(tenants, configuration, ticket);
        Sessions.Count(host).ShouldBe(0);
    }

    [Fact]
    public async Task WithoutTheTenants_EverythingButTheRootAnswers503()
    {
        await using var host = await CrmHost.StartAsync();
        host.Platform.FailEverything();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");
        var tenants = await host.GetAsync("/api/tenants");
        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, Guid.NewGuid());

        root.Status.ShouldBe(HttpStatusCode.OK);

        foreach (var answer in new[] { app, tenants, ticket })
        {
            answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.Text.ShouldBe(
                $$"""{"type":"about:blank","title":"Service Unavailable","status":503,"code":"PlatformUnavailable","detail":"{{PlatformFailure.Unavailable.Message}}"}""");
        }

        // What the platform said is in the log, and only there.
        ShouldTellNothing(root, app, tenants, ticket);
        host.Logs.Of(LogLevel.Warning).ShouldContain(line => line.Text.Contains(FakeStoryteller.FailureText, StringComparison.Ordinal));
    }

    // A reader without a credential: the platform answers 401 to everything.
    [Fact]
    public async Task APlatformThatRefusesTheReader_Is503ToACaller()
    {
        await using var host = await CrmHost.StartAsync();
        host.Platform.Fail(401);

        var tenants = await host.GetAsync("/api/tenants");

        (tenants.Status, tenants.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
        tenants.Json.GetProperty("detail").GetString().ShouldBe(PlatformFailure.Refused.Message);
    }

    [Theory]
    [InlineData(false, null, "STORYTELLER_ENDPOINT")]
    [InlineData(true, "", "STORYTELLER_KEY")]
    public async Task WithoutThePlatformsSettings_TheCrmStarts_AndAnswers503(bool endpoint, string? key, string missing)
    {
        await using var host = await CrmHost.StartAsync(options =>
        {
            options.Endpoint = endpoint;
            options.Key = key;
        });

        var root = await host.GetAsync("/");
        var tenants = await host.GetAsync("/api/tenants");

        root.Status.ShouldBe(HttpStatusCode.OK);
        root.Json.GetProperty("app").GetString().ShouldBe("crm");
        (tenants.Status, tenants.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
        tenants.IsProblem.ShouldBeTrue();
        host.Platform.Calls.ShouldBeEmpty();
        host.Logs.Of(LogLevel.Warning).ShouldContain(line => line.Message.Contains(missing, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.hr")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.cad")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.exe.acme.crm.rocket-skates")]
    [InlineData("rst.crm")]
    public async Task WithAKeyThatIsNotTheCrms_TheCrmDoesNotStart(string key)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => CrmHost.StartAsync(options => options.Key = key));

        exception.Message.ShouldContain("STORYTELLER_KEY");
        exception.Message.ShouldContain("@{organization}.{project}.{view}.rst.crm");
    }

    private static void ShouldTellNothing(params HostAnswer[] answers)
    {
        foreach (var answer in answers)
        {
            foreach (var word in PlatformsWords)
            {
                answer.Text.ShouldNotContain(word);
            }
        }
    }
}
