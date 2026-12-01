using System.Net;

using _42.Platform.Exhibition.Apps.Shared;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// LooneyCAD while the platform fails: it works from what it read before, says so, and tells nothing of what the
// platform answered. The JobInstance of the worker is a document of its own, so it can fail alone. And the start:
// without the platform the application runs and answers 503, with a wrong key it stops.
public class PlatformTests
{
    private static readonly string[] PlatformsWords = ["anvil fell", "SecretSauce", "line 42", "fuse box", "InvalidOperationException", "127.0.0.1"];

    [Fact]
    public async Task WithASnapshot_TheLedgeWorksOn_AndTheTenantIsStale()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        await host.TenantsAsync();

        host.Platform.FailEverything();
        host.Advance(ExhibitionAppHost.PastIdle);

        var tenants = await host.GetAsync("/api/tenants", session);
        var configuration = await host.GetAsync($"/api/tenants/{CadHost.AnvilLogistics}/configuration");
        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, session);

        tenants.Status.ShouldBe(HttpStatusCode.OK);
        tenants.Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            tenant.GetProperty("read").GetProperty("stale").GetBoolean()
            && tenant.GetProperty("read").GetProperty("readAt").GetString() == "2026-12-01T10:00:00Z"
            && tenant.GetProperty("read").GetProperty("error").GetProperty("code").GetString() == PlatformFailure.UnavailableCode
            && JsonValues.Has(tenant.GetProperty("settings"), "job"));
        configuration.Json.GetProperty("stale").GetBoolean().ShouldBeTrue();

        // The worker is the one of the last read too: the anvil hangs as before.
        simulation.Status.ShouldBe(HttpStatusCode.OK);
        simulation.Json.GetProperty("result").GetProperty("suspended").GetBoolean().ShouldBeTrue();
        simulation.Json.GetProperty("result").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);

        ShouldTellNothing(tenants, configuration, simulation);

        // When the platform is back, the next read is fresh again.
        host.Platform.Recover();
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.TenantsAsync()).ShouldAllBe(tenant => !tenant.GetProperty("read").GetProperty("stale").GetBoolean());
    }

    [Fact]
    public async Task WithoutASnapshot_TheTenantHasItsError_AndTheLedgeAnswers503()
    {
        await using var host = await CadHost.StartAsync();
        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);

        var tenants = await host.GetAsync("/api/tenants");
        var configuration = await host.GetAsync($"/api/tenants/{CadHost.AnvilLogistics}/configuration");
        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, Guid.NewGuid());

        tenants.Status.ShouldBe(HttpStatusCode.OK);
        tenants.Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            !JsonValues.Has(tenant, "settings")
            && tenant.GetProperty("read").GetRawText() == $$$"""{"version":null,"etag":null,"readAt":null,"stale":false,"error":{"code":"PlatformUnavailable","message":"{{{PlatformFailure.Unavailable.Message}}}"}}""");

        foreach (var answer in new[] { configuration, simulation })
        {
            answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("PlatformUnavailable");
        }

        ShouldTellNothing(tenants, configuration, simulation);
        Sessions.Count(host).ShouldBe(0);
    }

    [Fact]
    public async Task WithoutTheTenants_EverythingButTheRootAnswers503()
    {
        await using var host = await CadHost.StartAsync();
        host.Platform.FailEverything();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");
        var tenants = await host.GetAsync("/api/tenants");
        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, Guid.NewGuid());

        root.Status.ShouldBe(HttpStatusCode.OK);

        foreach (var answer in new[] { app, tenants, simulation })
        {
            answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.Text.ShouldBe(
                $$"""{"type":"about:blank","title":"Service Unavailable","status":503,"code":"PlatformUnavailable","detail":"{{PlatformFailure.Unavailable.Message}}"}""");
        }

        // What the platform said is in the log, and only there.
        ShouldTellNothing(root, app, tenants, simulation);
        host.Logs.Of(LogLevel.Warning).ShouldContain(line => line.Text.Contains(FakeStoryteller.FailureText, StringComparison.Ordinal));
    }

    // The tenant's document is read and the JobInstance's is not: LooneyCAD has no worker at the ledge. The tenant has
    // no job and a heavy part is not held. The tenant says so with its one read: stale, with the failure of the
    // JobInstance in the application's fixed words. Nothing of the platform's own words is told here either.
    [Fact]
    public async Task WithoutTheDocumentOfTheWorker_TheTenantHasNoJob_IsStale_AndNothingIsHeld()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        host.Platform.Fail(500, "InternalError", (route, key) => route == FakeStoryteller.ResolvedRoute && key == CadHost.Worker);

        var tenants = await host.GetAsync("/api/tenants");
        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-100t" }, session);

        var tenant = tenants.Json.GetProperty("tenants").EnumerateArray().ShouldHaveSingleItem();
        tenant.GetProperty("read").GetRawText().ShouldBe(
            $$$"""{"version":1,"etag":{{{tenant.GetProperty("read").GetProperty("etag").GetRawText()}}},"readAt":"2026-12-01T10:00:00Z","stale":true,"error":{"code":"PlatformUnavailable","message":"{{{PlatformFailure.Unavailable.Message}}}"}}""");
        tenant.GetProperty("settings").GetProperty("units").GetString().ShouldBe("imperial-ish");
        JsonValues.Has(tenant.GetProperty("settings"), "job").ShouldBeFalse();

        simulation.Status.ShouldBe(HttpStatusCode.OK);
        simulation.Json.GetProperty("result").GetProperty("suspended").GetBoolean().ShouldBeFalse();
        simulation.Json.GetProperty("result").GetProperty("hangTimeMs").GetInt32().ShouldBe(0);
        simulation.Json.GetProperty("result").GetProperty("verdict").GetString().ShouldBe(LedgeSimulation.DriftedAtOnce);

        ShouldTellNothing(tenants, simulation);
        host.Logs.Of(LogLevel.Warning).ShouldContain(line => line.Message.Contains(CadHost.Worker, StringComparison.Ordinal));

        // With the document back, the worker is too, and the tenant is whole.
        host.Platform.Recover();
        host.Advance(ExhibitionAppHost.PastIdle);
        var whole = await host.TenantAsync(CadHost.AnvilLogistics);

        whole.GetProperty("settings").GetProperty("job").GetProperty("suspend").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);
        whole.GetProperty("read").GetProperty("stale").GetBoolean().ShouldBeFalse();
        whole.GetProperty("read").GetProperty("error").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        (await CadHost.DropAsync(host, "anvil-100t", session)).GetProperty("suspended").GetBoolean().ShouldBeTrue();
    }

    // A JobInstance that was read once stays as it was read while its reads fail, as a tenant's document does. The
    // tenant's own document goes on: its delay moves, and the hang time of the worker waits for the next good read.
    // Meanwhile the tenant is stale, so a visitor who waits for the new hang time sees why it does not come.
    [Fact]
    public async Task ADocumentOfTheWorkerThatFailsLater_StaysAsItWasRead_AndTheTenantIsStaleMeanwhile()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        await host.TenantsAsync();

        host.Stage.PatchConfiguration(CadHost.Department, CadHost.Replace("/physics/gravityDelayMs", 8000));
        host.Platform.Fail(500, "InternalError", (route, key) => route == FakeStoryteller.ResolvedRoute && key == CadHost.Worker);
        host.Advance(ExhibitionAppHost.PastIdle);

        var tenant = await host.TenantAsync(CadHost.AnvilLogistics);
        var settings = tenant.GetProperty("settings");
        var anvil = await CadHost.DropAsync(host, "anvil-1t", session);

        settings.GetProperty("physics").GetProperty("gravityDelayMs").GetInt32().ShouldBe(8000);
        settings.GetProperty("job").GetProperty("suspend").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);
        tenant.GetProperty("read").GetProperty("stale").GetBoolean().ShouldBeTrue();
        tenant.GetProperty("read").GetProperty("error").GetProperty("code").GetString().ShouldBe("PlatformUnavailable");
        tenant.GetProperty("read").GetProperty("readAt").GetString().ShouldBe("2026-12-01T10:01:01Z");
        anvil.GetProperty("suspended").GetBoolean().ShouldBeTrue();
        anvil.GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);

        host.Platform.Recover();
        host.Advance(ExhibitionAppHost.PastIdle);

        (await CadHost.DropAsync(host, "anvil-1t", session)).GetProperty("hangTimeMs").GetInt32().ShouldBe(8000);
        (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("read").GetProperty("stale").GetBoolean().ShouldBeFalse();
    }

    // A reader without a credential: the platform answers 401 to everything.
    [Fact]
    public async Task APlatformThatRefusesTheReader_Is503ToACaller()
    {
        await using var host = await CadHost.StartAsync();
        host.Platform.Fail(401);

        var tenants = await host.GetAsync("/api/tenants");

        (tenants.Status, tenants.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
        tenants.Json.GetProperty("detail").GetString().ShouldBe(PlatformFailure.Refused.Message);
    }

    [Theory]
    [InlineData(false, null, "STORYTELLER_ENDPOINT")]
    [InlineData(true, "", "STORYTELLER_KEY")]
    public async Task WithoutThePlatformsSettings_LooneyCadStarts_AndAnswers503(bool endpoint, string? key, string missing)
    {
        await using var host = await CadHost.StartAsync(options =>
        {
            options.Endpoint = endpoint;
            options.Key = key;
        });

        var root = await host.GetAsync("/");
        var tenants = await host.GetAsync("/api/tenants");

        root.Status.ShouldBe(HttpStatusCode.OK);
        root.Json.GetProperty("app").GetString().ShouldBe("cad");
        (tenants.Status, tenants.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
        tenants.IsProblem.ShouldBeTrue();
        host.Platform.Calls.ShouldBeEmpty();
        host.Logs.Of(LogLevel.Warning).ShouldContain(line => line.Message.Contains(missing, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.crm")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.hr")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.exe.acme.cad.anvil-logistics")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.uxe.acme.cad.anvil-logistics.gravity-suspension-worker")]
    [InlineData("rst.cad")]
    public async Task WithAKeyThatIsNotTheOneOfCad_LooneyCadDoesNotStart(string key)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => CadHost.StartAsync(options => options.Key = key));

        exception.Message.ShouldContain("STORYTELLER_KEY");
        exception.Message.ShouldContain("@{organization}.{project}.{view}.rst.cad");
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
