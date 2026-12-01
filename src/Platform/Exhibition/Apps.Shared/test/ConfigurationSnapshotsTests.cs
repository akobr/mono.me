using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The snapshots of the tenants' configurations: one read per key at the pace of its interval whatever the number of
// callers, at both speeds, the last good one kept as stale after a failure, and none for a key that the directory does
// not hold. The pace with a client that polls is in ReadPaceTests, the wait for a slow read in WaitBudgetTests.
public class ConfigurationSnapshotsTests
{
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(3);

    // Nine tenths of the two intervals: from then on a read is due.
    private static readonly TimeSpan IdleDue = TimeSpan.FromSeconds(27);
    private static readonly TimeSpan LiveDue = TimeSpan.FromSeconds(2.7);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    private static readonly string[] Tenants = [SampleHost.RocketSkates, SampleHost.TunnelPainting, SampleHost.TalentAcquisition];

    // The interval is thirty seconds, and a read is due once nine tenths of it have passed.
    [Fact]
    public async Task AConfiguration_IsReadOnce_UntilTwentySevenSecondsHavePassed_WhileTheStageIsIdle()
    {
        await using var host = await SampleHost.StartAsync();

        await ReadManyAsync(host);
        ReadsOf(host).ShouldBe([1, 1, 1]);

        host.Advance(IdleDue - Moment);
        await ReadManyAsync(host);
        ReadsOf(host).ShouldBe([1, 1, 1]);

        host.Advance(Moment);
        await ReadManyAsync(host);
        ReadsOf(host).ShouldBe([2, 2, 2]);
    }

    // Three seconds, so a read is due after 2.7.
    [Fact]
    public async Task AConfiguration_IsReadOnce_UntilNineTenthsOfThreeSecondsHavePassed_WhileTheStageIsLive()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");

        await ReadManyAsync(host);
        host.Advance(LiveDue - Moment);
        await ReadManyAsync(host);
        ReadsOf(host).ShouldBe([1, 1, 1]);

        host.Advance(Moment);
        await ReadManyAsync(host);
        ReadsOf(host).ShouldBe([2, 2, 2]);
    }

    [Fact]
    public async Task TheSpeed_FollowsTheStage()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Director = true);
        var watch = host.Services.GetRequiredService<StageWatch>();

        // Idle: three seconds are not enough.
        await host.TenantsAsync();
        await watch.Asking;
        host.Advance(LiveInterval);
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe([1, 1, 1]);

        // A run starts. The watch asks every five seconds, so the next request learns it, and the one after reads.
        host.Director.Live = true;
        host.Advance(StageWatch.AskInterval);
        await host.TenantsAsync();
        await watch.Asking;
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe([2, 2, 2]);

        host.Advance(LiveInterval);
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe([3, 3, 3]);

        // The run is over: back to thirty seconds.
        host.Director.Live = false;
        host.Advance(StageWatch.AskInterval);
        await host.TenantsAsync();
        await watch.Asking;
        var reads = ReadsOf(host);

        host.Advance(LiveInterval);
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe(reads);
    }

    [Fact]
    public async Task TheIntervals_AreSettings()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:Idle:Configuration"] = "00:00:10");

        await host.TenantsAsync();
        host.Advance(TimeSpan.FromSeconds(9) - Moment);
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe([1, 1, 1]);

        host.Advance(Moment);
        await host.TenantsAsync();
        ReadsOf(host).ShouldBe([2, 2, 2]);
    }

    [Fact]
    public async Task CallersAtOnce_WaitForOneReadOfTheKey()
    {
        await using var host = await SampleHost.StartAsync();
        await host.TenantsAsync();

        // The directory stays fresh for a minute, the configurations are due after thirty seconds.
        host.Advance(IdleInterval);
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);

        var callers = Enumerable.Range(0, 8).Select(_ => host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration")).ToList();
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

        // One request reached the platform. The clock stands still, so the wait budget is not over, and nobody was
        // answered from the old snapshot meanwhile.
        host.Platform.Held.ShouldBe(1);
        callers.ShouldAllBe(caller => !caller.IsCompleted);

        host.Platform.Release();
        var answers = await Task.WhenAll(callers);

        answers.ShouldAllBe(answer => answer.Status == HttpStatusCode.OK && !answer.Json.GetProperty("stale").GetBoolean());
        answers.Select(answer => answer.Json.GetProperty("readAt").GetString()).Distinct().ShouldBe(["2026-12-01T10:00:30Z"]);
        host.Platform.Count(FakeStoryteller.ResolvedRoute, SampleHost.RocketSkates).ShouldBe(2);
    }

    // The library sends the tag of its last answer, and the platform answers an unchanged document without a body.
    [Fact]
    public async Task AnUnchangedDocument_IsNotSentAgain_AndCountsAsRead()
    {
        await using var host = await SampleHost.StartAsync();
        var first = await host.TenantAsync(SampleHost.RocketSkates);

        host.Advance(IdleInterval);
        var second = await host.TenantAsync(SampleHost.RocketSkates);

        host.Platform.Calls.Where(call => call.Route == FakeStoryteller.ResolvedRoute && call.Key == SampleHost.RocketSkates)
            .Select(call => call.Status).ShouldBe([200, 304]);
        Read(second, "etag").GetString().ShouldBe(Read(first, "etag").GetString());
        Read(first, "readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
        Read(second, "readAt").GetString().ShouldBe("2026-12-01T10:00:30Z");
        JsonValues.AreEqual(first.GetProperty("settings"), second.GetProperty("settings")).ShouldBeTrue();
    }

    [Fact]
    public async Task AChangeOfAnAncestor_ReachesTheTenantAtItsNextRead_AndItsOwnVersionStays()
    {
        await using var host = await SampleHost.StartAsync();
        var before = await host.TenantAsync(SampleHost.RocketSkates);

        host.Stage.PatchConfiguration("sbt.acme", new JArray(new JObject { ["op"] = "replace", ["path"] = "/company/motto", ["value"] = "Now with fewer explosions." }));
        (await host.TenantAsync(SampleHost.RocketSkates)).GetProperty("settings").GetProperty("motto").GetString().ShouldBe("If it can explode, we already sell it.");

        host.Advance(IdleInterval);
        var after = await host.TenantAsync(SampleHost.RocketSkates);

        after.GetProperty("settings").GetProperty("motto").GetString().ShouldBe("Now with fewer explosions.");
        Read(after, "version").GetInt64().ShouldBe(1);
        Read(after, "etag").GetString().ShouldNotBe(Read(before, "etag").GetString());
    }

    [Fact]
    public async Task AReadThatFails_KeepsTheLastSnapshot_MarkedStale_UntilAReadWorksAgain()
    {
        await using var host = await SampleHost.StartAsync();
        var good = await host.TenantAsync(SampleHost.RocketSkates);

        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);
        host.Advance(IdleInterval);
        var stale = await host.TenantAsync(SampleHost.RocketSkates);

        Read(stale, "stale").GetBoolean().ShouldBeTrue();
        Read(stale, "error").GetProperty("code").GetString().ShouldBe("PlatformUnavailable");
        Read(stale, "error").GetProperty("message").GetString().ShouldBe(PlatformFailure.Unavailable.Message);
        Read(stale, "version").GetInt64().ShouldBe(1);
        Read(stale, "etag").GetString().ShouldBe(Read(good, "etag").GetString());
        Read(stale, "readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
        JsonValues.AreEqual(stale.GetProperty("settings"), good.GetProperty("settings")).ShouldBeTrue();

        var configuration = await host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration");
        configuration.Status.ShouldBe(HttpStatusCode.OK);
        configuration.Json.GetProperty("stale").GetBoolean().ShouldBeTrue();
        configuration.Json.GetProperty("content").GetProperty("crm").GetProperty("tickets").GetProperty("prefix").GetString().ShouldBe("BOOM");

        host.Platform.Recover();
        host.Advance(IdleInterval);
        var again = await host.TenantAsync(SampleHost.RocketSkates);

        Read(again, "stale").GetBoolean().ShouldBeFalse();
        Read(again, "error").ValueKind.ShouldBe(JsonValueKind.Null);
        Read(again, "readAt").GetString().ShouldBe("2026-12-01T10:01:00Z");
    }

    [Fact]
    public async Task ATenantThatWasNeverRead_HasItsError_AndNoSettings()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Fail(500, "InternalError", (route, key) => route == FakeStoryteller.ResolvedRoute && key == SampleHost.RocketSkates);

        var tenants = await host.TenantsAsync();
        var tenant = tenants.Single(item => item.GetProperty("key").GetString() == SampleHost.RocketSkates);

        tenant.TryGetProperty("settings", out _).ShouldBeFalse();
        tenant.GetProperty("read").GetRawText().ShouldBe(
            $$$"""{"version":null,"etag":null,"readAt":null,"stale":false,"error":{"code":"PlatformUnavailable","message":"{{{PlatformFailure.Unavailable.Message}}}"}}""");
        tenant.GetProperty("title").GetString().ShouldBe("BoomDesk for Rocket Skates");
        tenant.GetProperty("status").GetString().ShouldBe("Active");
        tenant.GetProperty("state").GetProperty("startedAt").ValueKind.ShouldBe(JsonValueKind.Null);

        // The other tenants are read as ever.
        tenants.Count(item => item.TryGetProperty("settings", out _)).ShouldBe(2);

        var configuration = await host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration");
        (configuration.Status, configuration.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));

        var action = await host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/things", new { thing = SampleApp.Anvil }, Guid.NewGuid());
        (action.Status, action.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
    }

    [Theory]
    [InlineData(401, null, "PlatformRefused")]
    [InlineData(403, "AccessDenied", "PlatformRefused")]
    [InlineData(404, null, "PlatformNotFound")]
    [InlineData(422, "binding.evaluation", "ConfigurationUnresolved")]
    [InlineData(429, "TooManyRequests", "PlatformUnavailable")]
    [InlineData(503, null, "PlatformUnavailable")]
    public async Task TheStatusOfThePlatform_DecidesTheCodeOfTheError_AndNothingElseOfItsAnswerIsTold(int status, string? errorCode, string code)
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Fail(status, errorCode, (route, _) => route == FakeStoryteller.ResolvedRoute);

        var tenant = await host.TenantAsync(SampleHost.RocketSkates);
        var error = Read(tenant, "error");

        error.GetProperty("code").GetString().ShouldBe(code);
        error.EnumerateObject().Select(member => member.Name).ShouldBe(["code", "message"]);
        new[] { PlatformFailure.Unavailable, PlatformFailure.Refused, PlatformFailure.NotFound, PlatformFailure.Unresolved }
            .ShouldContain(failure => failure.Code == code && failure.Message == error.GetProperty("message").GetString());

        // Whatever the platform said, a tenant without a snapshot is 503 to a caller.
        var configuration = await host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration");
        (configuration.Status, configuration.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
    }

    [Fact]
    public async Task AKeyThatTheDirectoryDoesNotHold_HasNoSnapshot_AndIsNeverRead()
    {
        await using var host = await SampleHost.StartAsync();
        var snapshots = host.Services.GetRequiredService<ConfigurationSnapshots>();

        // Before the directory was read, no key is one of it.
        (await snapshots.GetAsync(SampleHost.RocketSkates, TestContext.Current.CancellationToken)).ShouldBeNull();
        host.Platform.Calls.ShouldBeEmpty();

        await host.TenantsAsync();
        host.Platform.ClearCalls();

        foreach (var key in new[] { "exe.acme.hr.rocket-skates", "usg.acme.crm", "rst.crm", "sbt.acme", "exe.acme.crm.nonsense", SampleApp.JobKeyOf("acme", "cad", "anvil-logistics") })
        {
            (await snapshots.GetAsync(key, TestContext.Current.CancellationToken)).ShouldBeNull();
        }

        host.Platform.Calls.ShouldBeEmpty();
        (await snapshots.GetAsync(SampleHost.RocketSkates, TestContext.Current.CancellationToken))!.Snapshot.ShouldNotBeNull();
    }

    // As cad does: the JobInstance of a tenant is read by the rules of the tenant's own document.
    [Fact]
    public async Task AKeyThatTheApplicationReadsForATenant_HasASnapshotToo()
    {
        await using var host = await SampleHost.StartAsync(SampleHost.Cad, readsJob: true);
        var job = SampleApp.JobKeyOf("acme", "cad", "anvil-logistics");

        var tenant = await host.TenantAsync(SampleHost.AnvilLogistics);
        tenant.GetProperty("settings").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);

        await host.TenantsAsync();
        host.Platform.Count(FakeStoryteller.ResolvedRoute, job).ShouldBe(1);

        host.Stage.PatchConfiguration("cnt.acme.anvil-logistics", new JArray(new JObject { ["op"] = "replace", ["path"] = "/physics/gravityDelayMs", ["value"] = 8000 }));
        host.Advance(IdleInterval);
        (await host.TenantAsync(SampleHost.AnvilLogistics)).GetProperty("settings").GetProperty("hangTimeMs").GetInt32().ShouldBe(8000);
        host.Platform.Count(FakeStoryteller.ResolvedRoute, job).ShouldBe(2);

        // The JobInstance is no tenant.
        (await host.GetAsync($"/api/tenants/{job}/configuration")).Code.ShouldBe("TenantNotFound");
    }

    // The tenant has one read to show, and its settings come from both documents. So a JobInstance that cannot be read
    // makes the tenant stale with that failure, while the version, the tag and the time stay those of its own document.
    [Fact]
    public async Task AJobInstanceThatCannotBeRead_LeavesItsSettingsOut_AndTheTenantIsStaleWithThatFailure()
    {
        await using var host = await SampleHost.StartAsync(SampleHost.Cad, readsJob: true);
        host.Platform.Fail(403, "AccessDenied", (route, key) => route == FakeStoryteller.ResolvedRoute && key.StartsWith("uxe.", StringComparison.Ordinal));

        var tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        tenant.GetProperty("settings").TryGetProperty("hangTimeMs", out _).ShouldBeFalse();
        tenant.GetProperty("settings").GetProperty("seats").GetInt32().ShouldBe(8);
        Read(tenant, "stale").GetBoolean().ShouldBeTrue();
        Read(tenant, "error").GetRawText().ShouldBe($$"""{"code":"PlatformRefused","message":"{{PlatformFailure.Refused.Message}}"}""");
        Read(tenant, "version").GetInt64().ShouldBe(1);
        Read(tenant, "readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");

        // The tenant's own document is fresh, and says so where it is asked for alone.
        var configuration = await host.GetAsync($"/api/tenants/{SampleHost.AnvilLogistics}/configuration");
        configuration.Status.ShouldBe(HttpStatusCode.OK);
        configuration.Json.GetProperty("stale").GetBoolean().ShouldBeFalse();

        // With the JobInstance back, the tenant is whole again.
        host.Platform.Recover();
        host.Advance(IdleInterval);
        tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        tenant.GetProperty("settings").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);
        Read(tenant, "stale").GetBoolean().ShouldBeFalse();
        Read(tenant, "error").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    // A JobInstance that was read once and then fails: its settings stay as they were read, the tenant's own move on,
    // and the tenant says that not all of it is current.
    [Fact]
    public async Task AJobInstanceThatFailsLater_KeepsItsSettings_AndTheTenantIsStaleMeanwhile()
    {
        await using var host = await SampleHost.StartAsync(SampleHost.Cad, readsJob: true);
        await host.TenantsAsync();

        host.Stage.PatchConfiguration("cnt.acme.anvil-logistics", new JArray(new JObject { ["op"] = "replace", ["path"] = "/physics/gravityDelayMs", ["value"] = 8000 }));
        host.Stage.PatchConfiguration(SampleHost.AnvilLogistics, new JArray(new JObject { ["op"] = "replace", ["path"] = "/appUsage/seats", ["value"] = 9 }));
        host.Platform.Fail(500, "InternalError", (route, key) => route == FakeStoryteller.ResolvedRoute && key.StartsWith("uxe.", StringComparison.Ordinal));
        host.Advance(IdleInterval);

        var tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        tenant.GetProperty("settings").GetProperty("seats").GetInt32().ShouldBe(9);
        tenant.GetProperty("settings").GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);
        Read(tenant, "stale").GetBoolean().ShouldBeTrue();
        Read(tenant, "error").GetProperty("code").GetString().ShouldBe("PlatformUnavailable");
        Read(tenant, "version").GetInt64().ShouldBe(2);
        Read(tenant, "readAt").GetString().ShouldBe("2026-12-01T10:00:30Z");

        host.Platform.Recover();
        host.Advance(IdleInterval);
        tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        tenant.GetProperty("settings").GetProperty("hangTimeMs").GetInt32().ShouldBe(8000);
        Read(tenant, "stale").GetBoolean().ShouldBeFalse();
    }

    // A failure of the tenant's own document is the one that is told, whatever the JobInstance did. The two documents
    // are read ten seconds apart here, so each can fail in its own way.
    [Fact]
    public async Task WhenTheTenantsOwnDocumentFailsToo_ItsFailureIsTheOneThatIsTold()
    {
        await using var host = await SampleHost.StartAsync(SampleHost.Cad, readsJob: true);
        (await host.GetAsync($"/api/tenants/{SampleHost.AnvilLogistics}/configuration")).Status.ShouldBe(HttpStatusCode.OK);

        host.Advance(TimeSpan.FromSeconds(20));
        host.Platform.Fail(403, "AccessDenied", (route, key) => route == FakeStoryteller.ResolvedRoute && key.StartsWith("uxe.", StringComparison.Ordinal));
        Read(await host.TenantAsync(SampleHost.AnvilLogistics), "error").GetProperty("code").GetString().ShouldBe("PlatformRefused");

        // Ten seconds later the tenant's document is due and the JobInstance is not.
        host.Advance(TimeSpan.FromSeconds(10));
        host.Platform.Fail(422, "BindingFailed", (route, key) => route == FakeStoryteller.ResolvedRoute && key == SampleHost.AnvilLogistics);
        var tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        Read(tenant, "stale").GetBoolean().ShouldBeTrue();
        Read(tenant, "error").GetProperty("code").GetString().ShouldBe("ConfigurationUnresolved");
        host.Platform.Count(FakeStoryteller.ResolvedRoute, SampleApp.JobKeyOf("acme", "cad", "anvil-logistics")).ShouldBe(1);
    }

    // The log has a daily cap: a platform that is away for a while is one warning per key, not one per read.
    [Fact]
    public async Task ReadsThatKeepFailing_AreOneWarningPerKey_AndOneLineWhenTheyWorkAgain()
    {
        await using var host = await SampleHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);

        for (var round = 0; round < 5; round++)
        {
            host.Advance(IdleInterval);
            await host.TenantsAsync();
        }

        var warnings = host.Logs.Of(LogLevel.Warning, "_42.Platform.Exhibition");
        warnings.Count.ShouldBe(Tenants.Length);
        Tenants.ShouldAllBe(key => warnings.Count(line => line.Message.Contains(key, StringComparison.Ordinal)) == 1);

        host.Platform.Recover();
        host.Advance(IdleInterval);
        await host.TenantsAsync();

        host.Logs.Lines.Count(line => line.Message.EndsWith("is read again.", StringComparison.Ordinal)).ShouldBe(Tenants.Length);
    }

    private static JsonElement Read(JsonElement tenant, string member)
    {
        return tenant.GetProperty("read").GetProperty(member);
    }

    private static int[] ReadsOf(ExhibitionAppHost host)
    {
        return [.. Tenants.Select(key => host.Platform.Count(FakeStoryteller.ResolvedRoute, key))];
    }

    // Several reads of the tenants and of one configuration, alone and at once.
    private static async Task ReadManyAsync(ExhibitionAppHost host)
    {
        await host.TenantsAsync();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => host.TenantsAsync()));
        await Task.WhenAll(Tenants.Select(key => host.GetAsync($"/api/tenants/{key}/configuration")));
    }
}
