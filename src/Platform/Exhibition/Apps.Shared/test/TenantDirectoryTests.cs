using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using _42.Platform.Storyteller;

using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The directory of the tenants: the AppUsages of the Solution from the platform's catalog, read at the pace of its
// interval for everybody, kept after a failure, and the only source of the keys that the application reads. The pace
// with a client that polls is in ReadPaceTests, the wait for a slow read in WaitBudgetTests.
public class TenantDirectoryTests
{
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(60);

    // Nine tenths of the intervals of a minute and of five seconds: from then on a read is due.
    private static readonly TimeSpan IdleDue = TimeSpan.FromSeconds(54);
    private static readonly TimeSpan LiveDue = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task TheTenants_AreTheAppUsagesOfTheSolution_NamedByTheirKeys()
    {
        await using var host = await SampleHost.StartAsync();

        var directory = await Directory(host).GetAsync(TestContext.Current.CancellationToken);

        directory.Tenants.Select(tenant => tenant.Key).ShouldBe([SampleHost.RocketSkates, SampleHost.TunnelPainting, SampleHost.TalentAcquisition]);
        directory.ReadAt.ShouldBe(ExhibitStage.BaselineNow);

        var tenant = directory.Find(SampleHost.RocketSkates)!;
        (tenant.Company, tenant.Application, tenant.Department).ShouldBe(("acme", "crm", "rocket-skates"));
        tenant.Title.ShouldBe("BoomDesk for Rocket Skates");
        tenant.Labels.ShouldBe(["production", "renewal-due"]);
        tenant.GetStatus(ExhibitStage.BaselineNow).ShouldBe(AnnotationStatus.Active);

        (directory.Solution.Key, directory.Solution.Title).ShouldBe(("rst.crm", "CRM"));
        directory.Solution.Values.GetProperty("productOwner").GetString().ShouldBe("Dale Closer");
    }

    [Theory]
    [InlineData("hr", 4)]
    [InlineData("cad", 1)]
    [InlineData("social", 2)]
    public async Task EverySolution_HasItsOwnTenants(string solution, int count)
    {
        await using var host = await SampleHost.StartAsync(solution);

        var tenants = await host.TenantsAsync();

        tenants.Count.ShouldBe(count);
        tenants.ShouldAllBe(tenant => tenant.GetProperty("application").GetString() == solution);
    }

    // The application shows a tenant that is not in effect, so its list asks for the inactive ones too.
    [Fact]
    public async Task ATenantThatIsNotInEffect_IsListedWithItsStatus()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Stage = stage =>
        {
            stage.PatchAnnotation(SampleHost.RocketSkates, new JObject { ["IsDisabled"] = true });
            stage.PatchAnnotation(SampleHost.TunnelPainting, new JObject { ["ValidFrom"] = "2027-01-01T00:00:00Z" });
            stage.PatchAnnotation(SampleHost.TalentAcquisition, new JObject { ["ExpiresAt"] = "2026-11-30T00:00:00Z" });
        });

        var tenants = await host.TenantsAsync();

        tenants.Select(tenant => tenant.GetProperty("status").GetString()).ShouldBe(["Disabled", "Scheduled", "Expired"]);
        tenants.ShouldAllBe(tenant => JsonValues.Has(tenant, "settings"));
    }

    // Without the baseline of the stage, Rocket Skates expires on 2027-04-01 in Phoenix. The status is told by the
    // clock of the request, not kept from the read.
    [Fact]
    public async Task TheStatus_MovesWithTheClock()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Baseline = false);
        var expiry = new DateTimeOffset(2027, 4, 1, 7, 0, 0, TimeSpan.Zero);

        var tenant = (await Directory(host).GetAsync(TestContext.Current.CancellationToken)).Find(SampleHost.RocketSkates)!;

        tenant.ExpiresAt.ShouldBe(expiry);
        tenant.GetStatus(expiry.AddSeconds(-1)).ShouldBe(AnnotationStatus.Active);
        tenant.GetStatus(expiry).ShouldBe(AnnotationStatus.Expired);
    }

    // The interval is a minute, and a read is due once nine tenths of it have passed.
    [Fact]
    public async Task TheList_IsReadOnce_UntilFiftyFourSecondsHavePassed_WhileTheStageIsIdle()
    {
        await using var host = await SampleHost.StartAsync();

        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        host.Advance(IdleDue - Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        host.Advance(Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
    }

    // Five seconds, so a read is due after 4.5.
    [Fact]
    public async Task TheList_IsReadOnce_UntilNineTenthsOfFiveSecondsHavePassed_WhileTheStageIsLive()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");

        await ReadManyAsync(host);
        host.Advance(LiveDue - Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        host.Advance(Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
    }

    [Fact]
    public async Task TheIntervals_AreSettings()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:Idle:Tenants"] = "00:00:10");

        await ReadManyAsync(host);
        host.Advance(TimeSpan.FromSeconds(9) - Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        host.Advance(Moment);
        await ReadManyAsync(host);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
    }

    // The list of the catalog is the Solution, one page of its AppUsages and a read of each one; the directory adds a
    // read of the Solution for its title. Nothing else is asked for.
    [Fact]
    public async Task OneRead_OfTheDirectory_IsTheseCallsOfThePlatform()
    {
        await using var host = await SampleHost.StartAsync();

        await Directory(host).GetAsync(TestContext.Current.CancellationToken);

        host.Platform.Calls.Select(call => (call.Route, call.Key)).Order().ShouldBe(
        [
            (FakeStoryteller.AnnotationRoute, SampleHost.RocketSkates),
            (FakeStoryteller.AnnotationRoute, SampleHost.TunnelPainting),
            (FakeStoryteller.AnnotationRoute, SampleHost.TalentAcquisition),
            (FakeStoryteller.AnnotationRoute, "rst.crm"),
            (FakeStoryteller.AnnotationRoute, "rst.crm"),
            (FakeStoryteller.ListRoute, "rst.crm"),
        ]);
    }

    [Fact]
    public async Task CallersAtOnce_ShareOneRead()
    {
        await using var host = await SampleHost.StartAsync();
        var directory = Directory(host);
        host.Platform.Hold();

        var callers = Enumerable.Range(0, 8).Select(_ => directory.GetAsync(TestContext.Current.CancellationToken)).ToList();
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        callers.ShouldAllBe(caller => !caller.IsCompleted);

        host.Platform.Release();
        var snapshots = await Task.WhenAll(callers);

        snapshots.Distinct().Count().ShouldBe(1);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);
    }

    [Fact]
    public async Task AReadThatFails_KeepsTheLastList()
    {
        await using var host = await SampleHost.StartAsync();
        var first = await host.TenantsAsync();

        host.Platform.FailEverything();
        host.Advance(IdleInterval);
        var kept = await host.TenantsAsync();

        kept.Select(tenant => tenant.GetProperty("key").GetString()).ShouldBe(first.Select(tenant => tenant.GetProperty("key").GetString()));
        Directory(host).Cached!.ReadAt.ShouldBe(ExhibitStage.BaselineNow);

        // The failed read counts as the read of its interval, and the next one puts the list right.
        host.Platform.Recover();
        host.Stage.PatchAnnotation(SampleHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        (await host.TenantAsync(SampleHost.RocketSkates)).GetProperty("status").GetString().ShouldBe("Active");

        host.Advance(IdleInterval);
        (await host.TenantAsync(SampleHost.RocketSkates)).GetProperty("status").GetString().ShouldBe("Disabled");
    }

    [Fact]
    public async Task WithoutAList_AReadThatFails_Is503()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.FailEverything();

        foreach (var path in new[] { "/api/tenants", "/api/app", $"/api/tenants/{SampleHost.RocketSkates}/configuration" })
        {
            var answer = await host.GetAsync(path);

            answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("PlatformUnavailable");
        }

        // One read of the directory for the three requests: a failure counts as the read of its interval too.
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBeLessThanOrEqualTo(1);
        host.Platform.Count(FakeStoryteller.AnnotationRoute, "rst.crm").ShouldBeLessThanOrEqualTo(2);

        host.Platform.Recover();
        host.Advance(IdleInterval);
        (await host.TenantsAsync()).Count.ShouldBe(3);
    }

    // A caller with made-up keys reads nothing: the key never reaches the platform, and it does not even make the
    // directory read itself again when that is due.
    [Theory]
    [InlineData("exe.acme.crm.nonsense")]
    [InlineData("exe.acme.hr.rocket-skates")]
    [InlineData("EXE.acme.crm.rocket-skates")]
    [InlineData("exe.acme.crm.rocket-skates ")]
    [InlineData("rst.crm")]
    [InlineData("usg.acme.crm")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.exe.acme.crm.rocket-skates")]
    [InlineData("*")]
    public async Task AKeyThatTheDirectoryDoesNotHold_Is404_WithoutACallOfThePlatform(string key)
    {
        await using var host = await SampleHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.ClearCalls();
        host.Advance(TimeSpan.FromMinutes(10));

        var read = await host.GetAsync($"/api/tenants/{Uri.EscapeDataString(key)}/configuration");
        var action = await host.PostAsync($"/api/tenants/{Uri.EscapeDataString(key)}/things", new { thing = SampleApp.Anvil }, Guid.NewGuid());

        foreach (var answer in new[] { read, action })
        {
            answer.Status.ShouldBe(HttpStatusCode.NotFound);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("TenantNotFound");
            answer.Text.ShouldNotContain(key.Trim());
        }

        host.Platform.Calls.ShouldBeEmpty();
    }

    // A key that the directory holds is worth a fresh list: the status of the tenant decides what the application does.
    [Fact]
    public async Task AKeyThatTheDirectoryHolds_GetsTheListAsFreshAsItsInterval()
    {
        await using var host = await SampleHost.StartAsync();
        await host.TenantsAsync();

        host.Stage.PatchAnnotation(SampleHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        host.Advance(IdleInterval);
        var answer = await host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/things", new { thing = SampleApp.Anvil }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.Conflict);
        answer.Code.ShouldBe("TenantInactive");
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
    }

    private static TenantDirectory Directory(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<TenantDirectory>();
    }

    // Several reads, alone and at once.
    private static async Task ReadManyAsync(ExhibitionAppHost host)
    {
        await host.TenantsAsync();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => host.TenantsAsync()));
        (await host.GetAsync("/api/app")).Status.ShouldBe(HttpStatusCode.OK);
    }
}
